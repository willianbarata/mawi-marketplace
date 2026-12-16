using System.Globalization;
using System.Text;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Catalog.Domain;
using Mawi.Market.Modules.Partners.Contracts;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.Modules.Taxonomy.Contracts;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;
using Microsoft.Extensions.Logging;
using MiniExcelLibs;

namespace Mawi.Market.Modules.Catalog.Application;

public sealed record ImportTemplateDto(byte[] Bytes, string ContentType, string FileName);

/// <summary>Gera planilha modelo CSV ou XLSX para importação de produtos de varejo (SPEC-CAT-002 RN-CAT2-08).</summary>
public sealed record GetImportTemplateQuery(string Format) : IQuery<ImportTemplateDto>;

internal sealed class GetImportTemplateHandler(ISellerContext context, ICurrentUser user, ISellerDirectory sellers)
    : IQueryHandler<GetImportTemplateQuery, ImportTemplateDto>
{
    public async Task<Result<ImportTemplateDto>> Handle(GetImportTemplateQuery request, CancellationToken cancellationToken)
    {
        if (!await Roles.CanEdit(sellers, user, context.RequireSellerId(), cancellationToken))
        {
            return Roles.Forbidden;
        }

        var format = (request.Format ?? "csv").Trim().ToLowerInvariant();
        if (format == "xlsx")
        {
            var rows = new[]
            {
                new Dictionary<string, object?>
                {
                    ["sku"] = "CAM-P-PRT",
                    ["nome"] = "Camiseta Algodão Básica",
                    ["variacao"] = "Preta P",
                    ["categoria"] = "Roupas",
                    ["preco"] = "79,90",
                    ["estoque"] = 15,
                    ["cor"] = "Preta",
                    ["tamanho"] = "P",
                    ["ean"] = "7891234567890",
                    ["marca"] = "MAWI Basic",
                    ["descricao"] = "Camiseta 100% algodão fio 30.1",
                    ["peso_g"] = 250,
                    ["largura_cm"] = 20,
                    ["altura_cm"] = 4,
                    ["comprimento_cm"] = 28,
                    ["publicar"] = "sim",
                },
            };
            using var ms = new MemoryStream();
            ms.SaveAs(rows);
            return new ImportTemplateDto(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "modelo-produtos-mawi.xlsx");
        }

        const string csv =
            "sku;nome;variacao;categoria;preco;estoque;cor;tamanho;ean;marca;descricao;peso_g;largura_cm;altura_cm;comprimento_cm;publicar\r\n" +
            "CAM-P-PRT;Camiseta Algodão Básica;Preta P;Roupas;79,90;15;Preta;P;7891234567890;MAWI Basic;Camiseta 100% algodão fio 30.1;250;20;4;28;sim\r\n";
        var bom = Encoding.UTF8.GetPreamble();
        var body = Encoding.UTF8.GetBytes(csv);
        var combined = new byte[bom.Length + body.Length];
        Buffer.BlockCopy(bom, 0, combined, 0, bom.Length);
        Buffer.BlockCopy(body, 0, combined, bom.Length, body.Length);
        return new ImportTemplateDto(combined, "text/csv; charset=utf-8", "modelo-produtos-mawi.csv");
    }
}

/// <summary>Importação em lote CSV/XLSX com upsert por SKU e relatório de erros por linha (CA-CAT2-07).</summary>
public sealed record ImportProductsCommand(string FileName, byte[] Bytes) : ICommand<ImportProductsResultDto>;

internal sealed class ImportProductsHandler(
    IRetailCatalogStore store,
    ISellerContext context,
    ICurrentUser user,
    ISellerDirectory sellers,
    ICategoryDirectory categories,
    ItemRules rules,
    IClock clock,
    ILogger<ImportProductsHandler> logger,
    IPartnerIntegrationGuard? partnerGuard = null)
    : ICommandHandler<ImportProductsCommand, ImportProductsResultDto>
{
    public const int MaxRows = 1000;
    public const long MaxBytes = 5 * 1024 * 1024;

    public async Task<Result<ImportProductsResultDto>> Handle(ImportProductsCommand request, CancellationToken cancellationToken)
    {
        var sellerId = context.RequireSellerId();
        if (!await Roles.CanEdit(sellers, user, sellerId, cancellationToken))
        {
            return Roles.Forbidden;
        }

        var partnerCheck = await RetailMap.CheckNotManagedByPartnerAsync(partnerGuard, sellerId, forStock: false, cancellationToken);
        if (partnerCheck.IsFailure)
        {
            return partnerCheck.Error;
        }

        if (request.Bytes is null || request.Bytes.Length == 0 || request.Bytes.Length > MaxBytes)
        {
            return CatalogErrors.ImportFileInvalid;
        }

        var ext = Path.GetExtension(request.FileName ?? string.Empty).ToLowerInvariant();
        if (ext is not (".csv" or ".xlsx"))
        {
            return CatalogErrors.ImportFileInvalid;
        }

        List<(int LineNumber, Dictionary<string, string> Columns)> parsedRows;
        try
        {
            parsedRows = ext == ".xlsx" ? ParseXlsx(request.Bytes) : ParseCsv(request.Bytes);
        }
        catch
        {
            return CatalogErrors.ImportFileInvalid;
        }

        if (parsedRows.Count == 0)
        {
            return CatalogErrors.ImportFileInvalid;
        }

        if (parsedRows.Count > MaxRows)
        {
            return CatalogErrors.ImportTooManyRows;
        }

        var storeCategories = await categories.ListByVerticalAsync(RetailMap.StoresVertical, cancellationToken);
        var now = clock.UtcNow;
        var seenSkus = new HashSet<string>(StringComparer.Ordinal);
        var errors = new List<ImportLineErrorDto>();
        var created = 0;
        var updated = 0;

        foreach (var (lineNumber, row) in parsedRows)
        {
            var skuRaw = Get(row, "sku");
            var normalizedSku = ProductVariant.NormalizeSku(skuRaw);
            if (skuRaw.Length is < ProductVariant.SkuMinLength or > ProductVariant.SkuMaxLength)
            {
                errors.Add(new(lineNumber, skuRaw, "sku", CatalogErrors.InvalidVariant.Code, "Informe um SKU de 2 a 60 caracteres."));
                continue;
            }

            if (!seenSkus.Add(normalizedSku))
            {
                errors.Add(new(lineNumber, skuRaw, "sku", CatalogErrors.SkuDuplicate.Code, "SKU repetido na mesma planilha."));
                continue;
            }

            var name = Get(row, "nome", "name");
            if (name.Length is < Product.NameMinLength or > Product.NameMaxLength)
            {
                errors.Add(new(lineNumber, skuRaw, "nome", CatalogErrors.InvalidProduct.Code, "Nome do produto deve ter de 2 a 120 caracteres."));
                continue;
            }

            var categoryRaw = Get(row, "categoria", "category");
            var category = ResolveCategory(storeCategories, categoryRaw);
            if (category is null || category.Hidden)
            {
                errors.Add(new(lineNumber, skuRaw, "categoria", CatalogErrors.CategoryNotFound.Code, $"Categoria '{categoryRaw}' não encontrada na vertical Lojas."));
                continue;
            }

            if (category.Rules.Prohibited)
            {
                errors.Add(new(lineNumber, skuRaw, "categoria", CatalogErrors.CategoryProhibited.Code, "Categoria proibida na plataforma."));
                continue;
            }

            var priceCents = ParsePriceCents(Get(row, "preco", "price"), Get(row, "preco_centavos", "price_cents"));
            if (priceCents is null || priceCents.Value <= 0)
            {
                errors.Add(new(lineNumber, skuRaw, "preco", CatalogErrors.InvalidVariant.Code, "Informe um preço válido maior que zero (ex.: 79,90)."));
                continue;
            }

            var stockRaw = Get(row, "estoque", "stock");
            if (!int.TryParse(string.IsNullOrWhiteSpace(stockRaw) ? "0" : stockRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var stock) || stock < 0)
            {
                errors.Add(new(lineNumber, skuRaw, "estoque", CatalogErrors.InvalidVariant.Code, "Estoque deve ser um número inteiro maior ou igual a zero."));
                continue;
            }

            var barcode = NullIfEmpty(Get(row, "ean", "barcode", "gtin"));
            if (!ProductVariant.IsValidBarcode(barcode))
            {
                errors.Add(new(lineNumber, skuRaw, "ean", CatalogErrors.InvalidVariant.Code, "Código de barras EAN/GTIN deve ter 8, 12, 13 ou 14 dígitos."));
                continue;
            }

            var weight = ParsePositiveInt(Get(row, "peso_g", "weight_grams"), 500);
            var width = ParsePositiveInt(Get(row, "largura_cm", "width_cm"), 20);
            var height = ParsePositiveInt(Get(row, "altura_cm", "height_cm"), 10);
            var length = ParsePositiveInt(Get(row, "comprimento_cm", "length_cm"), 20);
            if (weight is null || width is null || height is null || length is null)
            {
                errors.Add(new(lineNumber, skuRaw, "peso_g", CatalogErrors.InvalidProduct.Code, "Peso e dimensões devem ser inteiros maiores que zero."));
                continue;
            }

            var variantName = Get(row, "variacao", "variant");
            if (string.IsNullOrWhiteSpace(variantName))
            {
                variantName = "Padrão";
            }

            var options = new Dictionary<string, string>();
            var color = Get(row, "cor", "color");
            var size = Get(row, "tamanho", "size");
            if (!string.IsNullOrWhiteSpace(color))
            {
                options["cor"] = color;
            }

            if (!string.IsNullOrWhiteSpace(size))
            {
                options["tamanho"] = size;
            }

            var brand = NullIfEmpty(Get(row, "marca", "brand"));
            var description = NullIfEmpty(Get(row, "descricao", "description"));
            var publishFlag = ParseBool(Get(row, "publicar", "publish"));

            var existingProduct = await store.FindProductByVariantNormalizedSkuAsync(normalizedSku, cancellationToken);
            if (existingProduct is not null)
            {
                var target = existingProduct.Variants.Single(v => v.NormalizedSku == normalizedSku);
                var oldPrice = target.PriceCents;
                var min30 = await store.MinRegularPricesSinceAsync([target.Id], now.Subtract(RetailMap.PromoHistoryWindow), cancellationToken);
                var nextVariants = existingProduct.Variants.Select(v => v.Id == target.Id
                    ? new VariantDraft(v.Id, skuRaw, variantName, options.Count > 0 ? options : v.Options, barcode, priceCents.Value, v.PromoPriceCents, v.PromoStartsAt, v.PromoEndsAt, stock, v.Active)
                    : new VariantDraft(v.Id, v.Sku, v.Name, v.Options, v.Barcode, v.PriceCents, v.PromoPriceCents, v.PromoStartsAt, v.PromoEndsAt, v.StockOnHand, v.Active)).ToList();

                var updDraft = new ProductDraft(category.Id, name, description ?? existingProduct.Description, brand ?? existingProduct.Brand, weight.Value, width.Value, height.Value, length.Value, existingProduct.Attributes, nextVariants);
                var updResult = existingProduct.Update(updDraft, now, id => min30.TryGetValue(id, out var m) ? m : null);
                if (updResult.IsFailure)
                {
                    errors.Add(new(lineNumber, skuRaw, "produto", updResult.Error.Code, updResult.Error.Message));
                    continue;
                }

                if (oldPrice != target.PriceCents)
                {
                    store.Add(VariantPriceHistory.Record(sellerId, target.Id, target.PriceCents, now));
                }

                if (publishFlag && !existingProduct.IsListed)
                {
                    var check = await RetailMap.PublishChecksAsync(rules, sellerId, existingProduct, category, cancellationToken);
                    if (check.IsFailure)
                    {
                        errors.Add(new(lineNumber, skuRaw, "publicar", check.Error.Code, check.Error.Message));
                        continue;
                    }

                    existingProduct.Publish(now);
                }

                updated++;
            }
            else
            {
                var vDraft = new VariantDraft(null, skuRaw, variantName, options, barcode, priceCents.Value, null, null, null, stock);
                var pDraft = new ProductDraft(category.Id, name, description, brand, weight.Value, width.Value, height.Value, length.Value, null, [vDraft]);
                var createResult = Product.Create(sellerId, pDraft, now);
                if (createResult.IsFailure)
                {
                    errors.Add(new(lineNumber, skuRaw, "produto", createResult.Error.Code, createResult.Error.Message));
                    continue;
                }

                var product = createResult.Value;
                if (publishFlag)
                {
                    var check = await RetailMap.PublishChecksAsync(rules, sellerId, product, category, cancellationToken);
                    if (check.IsFailure)
                    {
                        errors.Add(new(lineNumber, skuRaw, "publicar", check.Error.Code, check.Error.Message));
                        continue;
                    }

                    product.Publish(now);
                }

                store.Add(product);
                foreach (var v in product.Variants)
                {
                    store.Add(VariantPriceHistory.Record(sellerId, v.Id, v.PriceCents, now));
                }

                created++;
            }
        }

        if (created > 0 || updated > 0)
        {
            await store.SaveChangesAsync(cancellationToken);
        }

        logger.LogInformation("Importação de produtos: loja {SellerId}, arquivo {File}, criados {Created}, atualizados {Updated}, erros {Failed}", sellerId, request.FileName, created, updated, errors.Count);
        return new ImportProductsResultDto(parsedRows.Count, created, updated, errors.Count, errors);
    }

    private static CategoryRef? ResolveCategory(IReadOnlyList<CategoryRef> categories, string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return null;
        }

        if (Guid.TryParse(input, out var id))
        {
            return categories.FirstOrDefault(c => c.Id == id);
        }

        return categories.FirstOrDefault(c =>
            string.Equals(c.Slug, input, StringComparison.OrdinalIgnoreCase)
            || string.Equals(c.Name, input, StringComparison.OrdinalIgnoreCase));
    }

    private static string Get(Dictionary<string, string> row, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (row.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val))
            {
                return val.Trim();
            }
        }

        return string.Empty;
    }

    private static string? NullIfEmpty(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static int? ParsePositiveInt(string raw, int defaultValue)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return defaultValue;
        }

        return int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed > 0 ? parsed : null;
    }

    private static long? ParsePriceCents(string decimalRaw, string centsRaw)
    {
        if (!string.IsNullOrWhiteSpace(centsRaw) && long.TryParse(centsRaw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var cents))
        {
            return cents;
        }

        if (string.IsNullOrWhiteSpace(decimalRaw))
        {
            return null;
        }

        var clean = decimalRaw.Replace("R$", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
        if (clean.Contains(',') && clean.Contains('.'))
        {
            clean = clean.Replace(".", string.Empty, StringComparison.Ordinal).Replace(',', '.');
        }
        else if (clean.Contains(','))
        {
            clean = clean.Replace(',', '.');
        }

        return decimal.TryParse(clean, NumberStyles.Number, CultureInfo.InvariantCulture, out var value)
            ? (long)Math.Round(value * 100m, MidpointRounding.AwayFromZero)
            : null;
    }

    private static bool ParseBool(string raw) =>
        raw.Trim().ToLowerInvariant() is "sim" or "s" or "true" or "1" or "yes";

    private static List<(int LineNumber, Dictionary<string, string> Columns)> ParseXlsx(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes);
        var rawRows = ms.Query(useHeaderRow: true).ToList();
        var result = new List<(int, Dictionary<string, string>)>(rawRows.Count);
        var lineNumber = 1;
        foreach (var raw in rawRows)
        {
            lineNumber++;
            if (raw is not IDictionary<string, object> dict)
            {
                continue;
            }

            var mapped = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var hasAny = false;
            foreach (var (k, v) in dict)
            {
                var key = NormalizeHeader(k);
                var val = v switch
                {
                    null => string.Empty,
                    IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
                    _ => v.ToString() ?? string.Empty,
                };
                if (!string.IsNullOrWhiteSpace(val))
                {
                    hasAny = true;
                }

                mapped[key] = val.Trim();
            }

            if (hasAny)
            {
                result.Add((lineNumber, mapped));
            }
        }

        return result;
    }

    private static List<(int LineNumber, Dictionary<string, string> Columns)> ParseCsv(byte[] bytes)
    {
        var text = Encoding.UTF8.GetString(bytes);
        if (text.StartsWith('\uFEFF'))
        {
            text = text[1..];
        }

        var lines = SplitCsvLines(text);
        if (lines.Count < 2)
        {
            return [];
        }

        var delimiter = DetectDelimiter(lines[0]);
        var headers = ParseCsvRow(lines[0], delimiter).Select(NormalizeHeader).ToList();
        var result = new List<(int, Dictionary<string, string>)>();
        for (var i = 1; i < lines.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i]))
            {
                continue;
            }

            var values = ParseCsvRow(lines[i], delimiter);
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var hasAny = false;
            for (var c = 0; c < headers.Count; c++)
            {
                var val = c < values.Count ? values[c].Trim() : string.Empty;
                if (!string.IsNullOrWhiteSpace(val))
                {
                    hasAny = true;
                }

                dict[headers[c]] = val;
            }

            if (hasAny)
            {
                result.Add((i + 1, dict));
            }
        }

        return result;
    }

    private static string NormalizeHeader(string header)
    {
        var trimmed = (header ?? string.Empty).Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(trimmed.Length);
        foreach (var ch in trimmed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(ch);
            }
        }

        return sb.ToString();
    }

    private static char DetectDelimiter(string headerLine) =>
        headerLine.Count(c => c == ';') >= headerLine.Count(c => c == ',') ? ';' : ',';

    private static List<string> SplitCsvLines(string text)
    {
        var lines = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch == '"')
            {
                inQuotes = !inQuotes;
                current.Append(ch);
            }
            else if (!inQuotes && (ch == '\n' || ch == '\r'))
            {
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                lines.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(ch);
            }
        }

        if (current.Length > 0)
        {
            lines.Add(current.ToString());
        }

        return lines;
    }

    private static List<string> ParseCsvRow(string line, char delimiter)
    {
        var cells = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"')
                    {
                        current.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    current.Append(ch);
                }
            }
            else if (ch == '"')
            {
                inQuotes = true;
            }
            else if (ch == delimiter)
            {
                cells.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(ch);
            }
        }

        cells.Add(current.ToString());
        return cells;
    }
}
