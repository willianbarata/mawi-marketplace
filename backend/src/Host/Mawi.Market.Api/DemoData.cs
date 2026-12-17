using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Modules.Audit.Contracts;
using Mawi.Market.Modules.Geo.Contracts;
using Mawi.Market.Modules.Listings.Domain;
using Mawi.Market.Modules.Listings.Infrastructure.Persistence;
using Mawi.Market.Modules.Taxonomy.Contracts;
using Mawi.Market.Modules.Taxonomy.Domain;
using Mawi.Market.Modules.Taxonomy.Infrastructure.Persistence;
using Mawi.Market.Modules.Catalog.Domain;
using Mawi.Market.Modules.Catalog.Infrastructure.Persistence;
using Mawi.Market.Modules.Geo.Domain;
using Mawi.Market.Modules.Geo.Infrastructure;
using Mawi.Market.Modules.Geo.Infrastructure.Persistence;
using NetTopologySuite.Geometries;
using Mawi.Market.Modules.Identity.Contracts;
using Mawi.Market.Modules.Identity.Domain;
using Mawi.Market.Modules.Identity.Infrastructure.Persistence;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.Modules.Partners.Contracts;
using Mawi.Market.Modules.Search.Contracts;
using Mawi.Market.Modules.Sellers.Domain;
using Mawi.Market.Modules.Sellers.Infrastructure;
using Mawi.Market.Modules.Sellers.Infrastructure.Persistence;
using Mawi.Market.SharedKernel.ValueObjects;
using Mawi.Market.Modules.Template.Domain;
using Mawi.Market.Modules.Template.Infrastructure.Persistence;
using SkiaSharp;

namespace Mawi.Market.Api;

/// <summary>
/// Dados FICTÍCIOS de demonstração da F0, só para desenvolvimento local: empresas, usuários e produtos.
/// As lojas são cadastradas de verdade no módulo sellers (aprovadas, com os donos como membros), com CNPJs fictícios.
/// Comando: dotnet run --project src/Host/Mawi.Market.Api -- seed-demo
/// </summary>
public static class DemoData
{
    public sealed record DemoSeller(Guid Id, string Name, string Kind, (string Name, long PriceCents)[] Products);

    public sealed record DemoUser(Guid Id, string Name, string Email, string Role, Guid[] SellerIds, string Phone);

    public static readonly DemoSeller[] Sellers =
    [
        new(G("5e11e001"), "Pizzaria Forno da Praça", "Restaurante",
        [
            ("Pizza calabresa grande", 5990), ("Pizza marguerita grande", 5490), ("Pizza quatro queijos grande", 6290),
            ("Refrigerante 2 L", 1290), ("Borda recheada", 900),
        ]),
        new(G("5e11e002"), "Água & Gás Nascente", "Revenda de água e gás",
        [
            ("Gás P13 (troca)", 11500), ("Água mineral 20 L (troca)", 1250), ("Água mineral 20 L (com galão)", 3990),
            ("Água mineral 1,5 L (fardo com 6)", 1890),
        ]),
        new(G("5e11e003"), "Lanchonete do Zé", "Restaurante",
        [
            ("X-Salada", 2290), ("X-Bacon", 2690), ("Batata frita média", 1490), ("Açaí 500 ml", 1990), ("Suco natural 500 ml", 990),
        ]),
        new(G("5e11e004"), "Bazar Central", "Loja",
        [
            ("Ventilador de mesa 30 cm", 14990), ("Jogo de panelas 5 peças", 18990), ("Garrafa térmica 1 L", 5990),
        ]),
    ];

    public static readonly DemoUser[] Users =
    [
        new(G("00a00001"), "Marina (dona da pizzaria)", "marina@demo.mawi.app", "Lojista", [Sellers[0].Id], "11900000011"),
        new(G("00a00002"), "Carlos (revenda de água e gás)", "carlos@demo.mawi.app", "Lojista", [Sellers[1].Id], "11900000012"),
        new(G("00a00003"), "José (lanchonete e bazar)", "jose@demo.mawi.app", "Lojista com duas empresas", [Sellers[2].Id, Sellers[3].Id], "11900000013"),
        new(G("00a00004"), "Ana (cliente)", "ana@demo.mawi.app", "Cliente", [], "11900000014"),
        new(G("00a00005"), "Bruno (entregador da pizzaria)", "bruno@demo.mawi.app", "Entregador", [], "11900000015"),
    ];

    /// <summary>Operadora fictícia do backoffice: entra pelo telefone (código simulado) e revisa lojas.</summary>
    public const string OperatorPhone = "11900000001";

    /// <summary>Jurídico fictício: único com acesso aos registros de acesso (RN-AUD-04).</summary>
    public const string LegalPhone = "11900000002";

    /// <summary>Segunda operadora financeira fictícia (dupla alçada em ajustes manuais, RN-FIN-01).</summary>
    public const string FinanceApproverPhone = "11900000003";

    public static async Task SeedAsync(IServiceProvider root, ILogger logger, CancellationToken cancellationToken = default)
    {
        await SeedOperatorAsync(root, logger, cancellationToken);
        await SeedSellersAsync(root, logger, cancellationToken);
        await SeedGeoAsync(root, logger, cancellationToken);
        await SeedCourierAndAddressAsync(root, logger, cancellationToken);
        await SeedCatalogAsync(root, logger, cancellationToken);
        await SeedListingsAsync(root, logger, cancellationToken);
        foreach (var seller in Sellers)
        {
            await using var scope = root.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ISellerContextSetter>().SetSeller(seller.Id);
            var db = scope.ServiceProvider.GetRequiredService<TemplateDbContext>();
            var existing = await db.Items.Select(i => i.Name).ToListAsync(cancellationToken);
            foreach (var (name, price) in seller.Products.Where(p => !existing.Contains(p.Name)))
            {
                db.Items.Add(TemplateItem.Create(seller.Id, name, price).Value);
            }

            await db.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Demo: {Seller} com {Count} produtos", seller.Name, seller.Products.Length);
        }

        try
        {
            await using var searchScope = root.CreateAsyncScope();
            var summary = await searchScope.ServiceProvider.GetRequiredService<ISearchReindexer>().ReindexAllAsync(cancellationToken);
            logger.LogInformation("Demo: busca reindexada ({Products} produtos, {Stores} lojas, {Listings} anúncios em {Ms} ms)", summary.ProductsIndexed, summary.StoresIndexed, summary.ListingsIndexed, summary.DurationMs);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Demo: não foi possível reindexar a busca (Typesense indisponível?)");
        }
    }

    private static async Task SeedOperatorAsync(IServiceProvider root, ILogger logger, CancellationToken cancellationToken)
    {
        await SeedStaffAsync(root, logger, OperatorPhone, "Olívia (operadora MAWI)", [SellersPermissions.Review, IdentityPermissions.Block, AuditPermissions.Read, GeoPermissions.Manage, TaxonomyPermissions.Manage, Mawi.Market.Modules.Payments.Contracts.PaymentsPermissions.Refund, Mawi.Market.Modules.Reviews.Contracts.ReviewsPermissions.Moderate, Mawi.Market.Modules.Finance.Contracts.FinancePermissions.Read, Mawi.Market.Modules.Finance.Contracts.FinancePermissions.Adjust, Mawi.Market.Modules.Finance.Contracts.FinancePermissions.Approve, Mawi.Market.Modules.Support.Contracts.SupportPermissions.Read, Mawi.Market.Modules.Support.Contracts.SupportPermissions.Manage, SearchPermissions.Reindex, PartnersPermissions.Manage, Mawi.Market.Modules.Listings.Contracts.ListingsPermissions.Manage, Mawi.Market.Modules.Trust.Contracts.TrustPermissions.Moderate, Mawi.Market.Modules.Trust.Contracts.TrustPermissions.Manage, Mawi.Market.Modules.Ads.Contracts.AdsPermissions.Manage, Mawi.Market.Modules.Couriers.Contracts.CouriersPermissions.Review, Mawi.Market.Modules.Couriers.Contracts.CouriersPermissions.Manage, Mawi.Market.Modules.Delivery.Contracts.DeliveryPermissions.Manage], cancellationToken);
        await SeedStaffAsync(root, logger, LegalPhone, "Lauro (jurídico MAWI)", [AuditPermissions.Legal, AuditPermissions.Read], cancellationToken);
        await SeedStaffAsync(root, logger, FinanceApproverPhone, "Helena (financeiro MAWI)", [Mawi.Market.Modules.Finance.Contracts.FinancePermissions.Read, Mawi.Market.Modules.Finance.Contracts.FinancePermissions.Adjust, Mawi.Market.Modules.Finance.Contracts.FinancePermissions.Approve], cancellationToken);
        // Lojistas e cliente demo também entram pelo celular (código simulado), com o mesmo id que é dono das lojas.
        foreach (var user in Users)
        {
            await SeedStaffAsync(root, logger, user.Phone, user.Name, [], cancellationToken, user.Id);
        }
    }

    private static async Task SeedStaffAsync(IServiceProvider root, ILogger logger, string phoneNumber, string name, string[] permissions, CancellationToken cancellationToken, Guid? id = null)
    {
        await using var scope = root.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var phone = Phone.Create(phoneNumber).Value;
        var account = await db.Accounts.SingleOrDefaultAsync(a => a.Phone == phone.Value, cancellationToken);
        if (account is null)
        {
            account = Account.Register(phone, DateTimeOffset.UtcNow, id is { } fixedId ? new AccountId(fixedId) : null);
            account.UpdateProfile(name, null, null, DateOnly.FromDateTime(DateTime.UtcNow));
            db.Accounts.Add(account);
        }

        account.GrantPermissions(permissions);
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Demo: {Name} no telefone {Phone}", name, phone.Formatted);
    }

    /// <summary>Lojas reais (schema sellers): aprovadas, com endereço fictício no centro de uma cidade de exemplo.</summary>
    private static async Task SeedSellersAsync(IServiceProvider root, ILogger logger, CancellationToken cancellationToken)
    {
        await using var scope = root.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SellersDbContext>();
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        for (var i = 0; i < Sellers.Length; i++)
        {
            var demo = Sellers[i];
            var id = new SellerId(demo.Id);
            if (await db.Sellers.AnyAsync(s => s.Id == id, cancellationToken))
            {
                continue;
            }

            var owners = Users.Where(u => u.SellerIds.Contains(demo.Id)).ToList();
            var cnpj = Cnpj.Create(SimulatedCnpjLookup.Make($"9{i + 1:D7}0001")).Value;
            var seller = Seller.Create(cnpj, new CompanyRecord($"{demo.Name} LTDA", demo.Name, null, true), owners[0].Id, now, id).Value;
            var owner = seller.MemberOf(owners[0].Id)!;
            var address = Address.Create("01001000", "Praça da Sé", $"{100 + i}", "Centro", "Cidade Exemplo", "SP").Value;
            seller.UpdateProfile(owner, null, Phone.Create($"1133{i + 1:D2}0000").Value, address);
            seller.SetPayout(owner, $"demo{i + 1}@demo.mawi.app");
            seller.Submit(owner, now);
            seller.Approve(Guid.Empty, now);
            if (demo.Kind.Contains("gás", StringComparison.OrdinalIgnoreCase))
            {
                var license = seller.AddLicense(owner, LicenseTypes.AnpGlpReseller, "ANP-DEMO-0001", today.AddYears(1), today, now).Value;
                seller.ReviewLicense(license.Id, true, Guid.Empty, null, today, now);
            }

            seller.ClearDomainEvents();
            db.Sellers.Add(seller);
            logger.LogInformation("Demo: loja {Seller} cadastrada e aprovada", demo.Name);
        }

        await db.SaveChangesAsync(cancellationToken);

        // Identidade visual (SPEC-SEL-003): semeia logo e capa simples na primeira loja demo se ainda estiverem vazias.
        var files = scope.ServiceProvider.GetRequiredService<IFileStorage>();
        var images = scope.ServiceProvider.GetRequiredService<IImageProcessor>();
        var pizzaria = await db.Sellers.Include(s => s.Members).SingleOrDefaultAsync(s => s.Id == new SellerId(Sellers[0].Id), cancellationToken);
        if (pizzaria is not null && (pizzaria.LogoKey is null || pizzaria.CoverKey is null))
        {
            var owner = pizzaria.Members.First(m => m.Role == SellerRole.Owner);
            if (pizzaria.LogoKey is null)
            {
                var logoBytes = RenderDemoPng(256, 256, new SKColor(0xD9, 0x38, 0x1E), new SKColor(0xF5, 0x9E, 0x0B));
                var processed = images.Process(logoBytes, 256)!;
                var key = $"public/sellers/{pizzaria.Id.Value:N}/logo/demo-logo.png";
                var thumbKey = $"public/sellers/{pizzaria.Id.Value:N}/logo/demo-logo_thumb.jpg";
                await files.PutAsync(key, new MemoryStream(processed.Original), processed.ContentType, cancellationToken);
                await files.PutAsync(thumbKey, new MemoryStream(processed.Thumbnail), "image/jpeg", cancellationToken);
                pizzaria.SetImage(owner, StoreImageSlot.Logo, key, thumbKey);
            }

            if (pizzaria.CoverKey is null)
            {
                var coverBytes = RenderDemoPng(960, 320, new SKColor(0x9A, 0x24, 0x12), new SKColor(0xD9, 0x38, 0x1E));
                var processed = images.Process(coverBytes, 800)!;
                var key = $"public/sellers/{pizzaria.Id.Value:N}/cover/demo-cover.png";
                var thumbKey = $"public/sellers/{pizzaria.Id.Value:N}/cover/demo-cover_thumb.jpg";
                await files.PutAsync(key, new MemoryStream(processed.Original), processed.ContentType, cancellationToken);
                await files.PutAsync(thumbKey, new MemoryStream(processed.Thumbnail), "image/jpeg", cancellationToken);
                pizzaria.SetImage(owner, StoreImageSlot.Cover, key, thumbKey);
            }

            await db.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Demo: logo e capa semeadas em {Seller}", pizzaria.TradeName);
        }
    }

    private static byte[] RenderDemoPng(int width, int height, SKColor primary, SKColor accent)
    {
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        var canvas = surface.Canvas;
        using var bgPaint = new SKPaint
        {
            Shader = SKShader.CreateLinearGradient(
                new SKPoint(0, 0),
                new SKPoint(width, height),
                [primary, accent],
                null,
                SKShaderTileMode.Clamp),
        };
        canvas.DrawRect(0, 0, width, height, bgPaint);

        using var ringPaint = new SKPaint
        {
            Color = new SKColor(0xFF, 0xFF, 0xFF, 0x45),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = Math.Max(4, Math.Min(width, height) / 24f),
            IsAntialias = true,
        };
        canvas.DrawCircle(width / 2f, height / 2f, Math.Min(width, height) * 0.32f, ringPaint);

        using var img = surface.Snapshot();
        using var data = img.Encode(SKEncodedImageFormat.Png, 90);
        return data.ToArray();
    }

    private sealed record DemoItem(string Section, string Category, string Name, long PriceCents, (string Name, long Price)[]? Sizes = null, string[]? Groups = null, Dictionary<string, string>? Attributes = null, bool HalfAndHalf = false, TimeOnly? From = null, TimeOnly? To = null);

    private sealed record DemoGroup(string Name, int Min, int Max, (string Name, long Price, Dictionary<string, long>? BySize)[] Options);

    private static readonly Dictionary<Guid, (DemoGroup[] Groups, DemoItem[] Items)> Menus = new()
    {
        [Sellers[0].Id] = (
            [new("Escolha a borda", 0, 1, [("Catupiry", 800, new() { ["Grande"] = 1000 }), ("Cheddar", 800, new() { ["Grande"] = 1000 })])],
            [
                new("Pizzas", "Pizza", "Calabresa", 0, [("Média", 4990), ("Grande", 5990)], ["Escolha a borda"], HalfAndHalf: true),
                new("Pizzas", "Pizza", "Marguerita", 0, [("Média", 4590), ("Grande", 5490)], ["Escolha a borda"], HalfAndHalf: true),
                new("Pizzas", "Pizza", "Quatro queijos", 0, [("Média", 5290), ("Grande", 6290)], ["Escolha a borda"], HalfAndHalf: true),
                new("Pizzas doces", "Doces", "Chocolate com morango", 0, [("Broto", 3290), ("Grande", 5890)]),
            ]),
        [Sellers[1].Id] = (
            [],
            [
                new("Gás", "Gás de cozinha", "Gás P13 (troca)", 11500, Attributes: new() { ["botijao"] = "P13", ["troca"] = "true" }),
                new("Água", "Água mineral", "Água mineral 20 L (troca)", 1250, Attributes: new() { ["volume"] = "20 L", ["com_vasilhame"] = "false" }),
                new("Água", "Água mineral", "Água mineral 20 L (com galão)", 3990, Attributes: new() { ["volume"] = "20 L", ["com_vasilhame"] = "true" }),
                new("Água", "Água mineral", "Água mineral 1,5 L (fardo com 6)", 1890, Attributes: new() { ["volume"] = "1,5 L", ["com_vasilhame"] = "false" }),
            ]),
        [Sellers[2].Id] = (
            [new("Adicionais", 0, 3, [("Bacon", 400, null), ("Ovo", 200, null), ("Cheddar", 300, null)])],
            [
                new("Café da manhã", "Lanches", "Pão na chapa com café", 900, From: new TimeOnly(6, 0), To: new TimeOnly(11, 0)),
                new("Lanches", "Lanches", "X-Salada", 2290, Groups: ["Adicionais"]),
                new("Lanches", "Lanches", "X-Bacon", 2690, Groups: ["Adicionais"]),
                new("Lanches", "Lanches", "Batata frita média", 1490),
                new("Açaí", "Açaí e sorvete", "Açaí 500 ml", 1990),
            ]),
    };

    /// <summary>Cardápios das lojas de Entrega (SPEC-CAT-001), já publicados. O Bazar (Lojas) entra na F3.</summary>
    private static async Task SeedCatalogAsync(IServiceProvider root, ILogger logger, CancellationToken cancellationToken)
    {
        Dictionary<string, Guid> categories;
        await using (var scope = root.CreateAsyncScope())
        {
            categories = (await scope.ServiceProvider.GetRequiredService<TaxonomyDbContext>().Categories
                    .Where(c => c.Vertical == Verticals.Delivery).ToListAsync(cancellationToken))
                .ToDictionary(c => c.Name, c => c.Id);
        }

        foreach (var (sellerId, (groups, items)) in Menus)
        {
            await using var scope = root.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ISellerContextSetter>().SetSeller(sellerId);
            var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
            if (await db.Sections.AnyAsync(cancellationToken))
            {
                continue;
            }

            var groupIds = new Dictionary<string, Guid>();
            foreach (var g in groups)
            {
                var group = OptionGroup.Create(sellerId, g.Name, g.Min, g.Max, [.. g.Options.Select(o => new OptionChoice(Guid.Empty, o.Name, o.Price, o.BySize, true))]).Value;
                db.OptionGroups.Add(group);
                groupIds[g.Name] = group.Id;
            }

            var sections = new Dictionary<string, MenuSection>();
            foreach (var demo in items)
            {
                if (!sections.TryGetValue(demo.Section, out var section))
                {
                    section = MenuSection.Create(sellerId, demo.Section, sections.Count).Value;
                    sections[demo.Section] = section;
                    db.Sections.Add(section);
                }

                var draft = new ItemDraft(
                    section.Id, categories[demo.Category], demo.Name, null, demo.PriceCents,
                    [.. (demo.Sizes ?? []).Select(z => new ItemSize(Guid.Empty, z.Name, z.Price))],
                    [.. (demo.Groups ?? []).Select(n => groupIds[n])],
                    demo.Attributes ?? [], demo.From, demo.To, demo.HalfAndHalf);
                var item = Item.Create(sellerId, draft, items.Count(i => i.Section == demo.Section && Array.IndexOf(items, i) < Array.IndexOf(items, demo))).Value;
                item.Publish();
                db.Items.Add(item);
            }

            await db.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Demo: cardápio com {Count} itens na loja {Seller}", items.Length, Sellers.Single(s => s.Id == sellerId).Name);
        }

        // Catálogo de varejo do Bazar Central (SPEC-CAT-002).
        Dictionary<string, Guid> storeCategories;
        await using (var scope = root.CreateAsyncScope())
        {
            storeCategories = (await scope.ServiceProvider.GetRequiredService<TaxonomyDbContext>().Categories
                    .Where(c => c.Vertical == Verticals.Stores).ToListAsync(cancellationToken))
                .ToDictionary(c => c.Name, c => c.Id);
        }

        if (storeCategories.Count > 0)
        {
            var bazarId = Sellers[3].Id;
            await using var scope = root.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ISellerContextSetter>().SetSeller(bazarId);
            var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
            if (!await db.Products.AnyAsync(cancellationToken))
            {
                var now = DateTimeOffset.UtcNow;
                var utilidades = storeCategories.GetValueOrDefault("Utilidades domésticas", storeCategories.Values.First());
                var eletro = storeCategories.GetValueOrDefault("Eletroportáteis", utilidades);

                var retailSeed = new[]
                {
                    new ProductDraft(
                        eletro,
                        "Ventilador de mesa 30 cm",
                        "Ventilador silencioso de 3 velocidades com oscilação lateral.",
                        "Brisa Casa",
                        2400, 34, 42, 26,
                        null,
                        [
                            new VariantDraft(null, "VENT-30-110V", "Preto 110V", new Dictionary<string, string> { ["cor"] = "Preto", ["voltagem"] = "110V" }, "7891000000011", 14990, null, null, null, 12),
                            new VariantDraft(null, "VENT-30-220V", "Preto 220V", new Dictionary<string, string> { ["cor"] = "Preto", ["voltagem"] = "220V" }, "7891000000028", 14990, null, null, null, 8),
                        ]),
                    new ProductDraft(
                        utilidades,
                        "Jogo de panelas 5 peças",
                        "Alumínio com revestimento antiaderente e tampas de vidro.",
                        "Cozinha Prática",
                        3800, 32, 24, 52,
                        null,
                        [
                            new VariantDraft(null, "PAN-5P-VM", "Vermelho", new Dictionary<string, string> { ["cor"] = "Vermelho" }, "7891000000035", 18990, 16990, now.AddHours(-1), now.AddDays(15), 10),
                            new VariantDraft(null, "PAN-5P-GR", "Grafite", new Dictionary<string, string> { ["cor"] = "Grafite" }, "7891000000042", 18990, null, null, null, 6),
                        ]),
                    new ProductDraft(
                        utilidades,
                        "Garrafa térmica 1 L",
                        "Ampola de vidro com conservação térmica de até 12 horas.",
                        "TermoLar",
                        680, 12, 31, 12,
                        null,
                        [
                            new VariantDraft(null, "GAR-1L-PT", "Preta 1 L", new Dictionary<string, string> { ["cor"] = "Preta" }, "7891000000059", 5990, null, null, null, 20),
                        ]),
                };

                foreach (var draft in retailSeed)
                {
                    var product = Product.Create(bazarId, draft, now).Value;
                    product.Publish(now);
                    db.Products.Add(product);
                    foreach (var v in product.Variants)
                    {
                        db.VariantPriceHistory.Add(VariantPriceHistory.Record(bazarId, v.Id, v.PriceCents, now));
                    }
                }

                await db.SaveChangesAsync(cancellationToken);
                logger.LogInformation("Demo: {Count} produtos de varejo na loja {Seller}", retailSeed.Length, Sellers[3].Name);
            }

            // Segundo lojista demo com produto de varejo (Marina / Pizzaria Forno da Praça) para carrinho multi-loja (SPEC-MKT-001).
            var pizzariaId = Sellers[0].Id;
            await using var pizzariaScope = root.CreateAsyncScope();
            pizzariaScope.ServiceProvider.GetRequiredService<ISellerContextSetter>().SetSeller(pizzariaId);
            var pizzariaDb = pizzariaScope.ServiceProvider.GetRequiredService<CatalogDbContext>();
            if (!await pizzariaDb.Products.AnyAsync(cancellationToken))
            {
                var now = DateTimeOffset.UtcNow;
                var utilidades = storeCategories.GetValueOrDefault("Utilidades domésticas", storeCategories.Values.First());
                var draft = new ProductDraft(
                    utilidades,
                    "Avental Forno da Praça",
                    "Avental de algodão reforçado com bolso frontal para cozinha e churrasco.",
                    "Forno da Praça",
                    350, 28, 3, 35,
                    null,
                    [
                        new VariantDraft(null, "AVENT-FP-01", "Único Terracota", new Dictionary<string, string> { ["cor"] = "Terracota" }, "7891000000103", 4990, null, null, null, 25),
                    ]);
                var product = Product.Create(pizzariaId, draft, now).Value;
                product.Publish(now);
                pizzariaDb.Products.Add(product);
                foreach (var v in product.Variants)
                {
                    pizzariaDb.VariantPriceHistory.Add(VariantPriceHistory.Record(pizzariaId, v.Id, v.PriceCents, now));
                }

                await pizzariaDb.SaveChangesAsync(cancellationToken);
                logger.LogInformation("Demo: 1 produto de varejo na loja {Seller}", Sellers[0].Name);
            }
        }
    }

    /// <summary>Bairros FICTÍCIOS da Cidade Exemplo: retângulos [lng mín, lat mín, lng máx, lat máx] em volta das ruas dos mapas simulados.</summary>
    private static readonly (string Name, double[] Box)[] Neighborhoods =
    [
        ("Centro", [-49.080, -22.328, -49.060, -22.312]),
        ("Jardim América", [-49.075, -22.312, -49.045, -22.295]),
        ("Vila Nova", [-49.100, -22.350, -49.075, -22.328]),
        ("Jardim Europa", [-49.060, -22.340, -49.035, -22.312]),
    ];

    /// <summary>Cidade Exemplo aberta, com bairros, e a área de entrega de cada loja demo (SPEC-GEO-001).</summary>
    private static async Task SeedGeoAsync(IServiceProvider root, ILogger logger, CancellationToken cancellationToken)
    {
        await using (var scope = root.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GeoDbContext>();
            var key = ServiceCity.KeyOf(SimulatedMaps.CityName, SimulatedMaps.State);
            if (!await db.Cities.AnyAsync(c => c.Key == key, cancellationToken))
            {
                var now = DateTimeOffset.UtcNow;
                var city = ServiceCity.Create(SimulatedMaps.CityName, SimulatedMaps.State, SimulatedMaps.IbgeCode, SimulatedMaps.CenterLatitude, SimulatedMaps.CenterLongitude, 12, null, now).Value;
                city.Open(now);
                city.ClearDomainEvents();
                db.Cities.Add(city);
                foreach (var (name, b) in Neighborhoods)
                {
                    db.Neighborhoods.Add(Neighborhood.Create(city.Id, name, Spatial.Polygon([[b[0], b[1]], [b[2], b[1]], [b[2], b[3]], [b[0], b[3]]])!));
                }

                await db.SaveChangesAsync(cancellationToken);
                logger.LogInformation("Demo: {City}/{State} aberta com {Count} bairros", city.Name, city.State, Neighborhoods.Length);
            }
        }

        // Faixas por loja: (origem, faixas). A do bazar é por bairros.
        var plans = new (double Lat, double Lng, BandSpec[] Bands)[]
        {
            (-22.3210, -49.0720, [new(BandKind.Radius, 2, null, null, 499, 30), new(BandKind.Radius, 5, null, null, 899, 45)]),
            (-22.3230, -49.0680, [new(BandKind.Radius, 3, null, null, 0, 40), new(BandKind.Radius, 8, null, null, 600, 60)]),
            (-22.3180, -49.0690, [new(BandKind.Radius, 1.5, null, null, 300, 25), new(BandKind.Radius, 3, null, null, 600, 35)]),
            (-22.3200, -49.0700, []),
        };
        for (var i = 0; i < Sellers.Length; i++)
        {
            await using var scope = root.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ISellerContextSetter>().SetSeller(Sellers[i].Id);
            var db = scope.ServiceProvider.GetRequiredService<GeoDbContext>();
            if (await db.DeliveryAreas.AnyAsync(cancellationToken))
            {
                continue;
            }

            var neighborhoods = await db.Neighborhoods.ToDictionaryAsync(n => n.Id, n => (Geometry)n.Area, cancellationToken);
            var named = await db.Neighborhoods.Where(n => n.Name == "Centro" || n.Name == "Jardim América").Select(n => n.Id).ToListAsync(cancellationToken);
            var (lat, lng, bands) = plans[i];
            if (bands.Length == 0)
            {
                bands = [new(BandKind.Neighborhoods, null, null, named, 790, 60)];
            }

            var area = DeliveryArea.Create(Sellers[i].Id);
            area.Replace(lat, lng, bands, neighborhoods);
            db.DeliveryAreas.Add(area);
            await db.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Demo: área de entrega de {Seller} com {Count} faixas", Sellers[i].Name, bands.Length);
        }
    }

    /// <summary>Bruno entra na equipe da pizzaria como entregador (SPEC-DLV-001) e a Ana ganha um endereço a 1 km dela (SPEC-ORD-001).</summary>
    private static async Task SeedCourierAndAddressAsync(IServiceProvider root, ILogger logger, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var bruno = Users[4];
        await using (var scope = root.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SellersDbContext>();
            var pizzaria = await db.Sellers.IgnoreQueryFilters().SingleAsync(s => s.Id == new SellerId(Sellers[0].Id), cancellationToken);
            if (pizzaria.MemberOf(bruno.Id) is null)
            {
                scope.ServiceProvider.GetRequiredService<ISellerContextSetter>().SetSeller(Sellers[0].Id);
                var owner = pizzaria.MemberOf(Users[0].Id)!;
                var invitation = pizzaria.Invite(owner, Phone.Create(bruno.Phone).Value, SellerRole.Courier, now).Value;
                if (pizzaria.Accept(invitation.Id, bruno.Id, invitation.Phone, now).IsFailure)
                {
                    throw new InvalidOperationException("Convite do entregador demo não pôde ser aceito.");
                }
                pizzaria.ClearDomainEvents();
                await db.SaveChangesAsync(cancellationToken);
                logger.LogInformation("Demo: {Name} entrou na pizzaria como entregador", bruno.Name);
            }
        }

        await using (var scope = root.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GeoDbContext>();
            var ana = Users[3].Id;
            if (!await db.Addresses.AnyAsync(a => a.AccountId == ana, cancellationToken))
            {
                var cityId = await db.Cities.Where(c => c.Key == ServiceCity.KeyOf(SimulatedMaps.CityName, SimulatedMaps.State)).Select(c => (Guid?)c.Id).SingleOrDefaultAsync(cancellationToken);
                var address = Address.Create("01001000", "Rua das Acácias", "45", "Jardim América", SimulatedMaps.CityName, SimulatedMaps.State, reference: "Portão azul").Value;
                var saved = SavedAddress.Create(ana, "Casa", address, -22.3150, -49.0650, null, true, cityId, now).Value;
                saved.ClearDomainEvents();
                db.Addresses.Add(saved);
                await db.SaveChangesAsync(cancellationToken);
                logger.LogInformation("Demo: endereço da Ana cadastrado");
            }
        }
    }

    /// <summary>Anúncios demo no Desapega (SPEC-CLS-001) para a vitrine local em Cidade Exemplo.</summary>
    private static async Task SeedListingsAsync(IServiceProvider root, ILogger logger, CancellationToken cancellationToken)
    {
        await using var scope = root.CreateAsyncScope();
        var listingsDb = scope.ServiceProvider.GetRequiredService<ListingsDbContext>();
        if (await listingsDb.Listings.AnyAsync(cancellationToken))
        {
            return;
        }

        var taxonomyDb = scope.ServiceProvider.GetRequiredService<TaxonomyDbContext>();
        var categories = (await taxonomyDb.Categories
                .Where(c => c.Vertical == Verticals.Classifieds && !c.Hidden)
                .ToListAsync(cancellationToken))
            .Where(c => !c.Rules.Prohibited)
            .ToDictionary(c => c.Name, c => c);

        if (categories.Count == 0)
        {
            return;
        }

        var files = scope.ServiceProvider.GetRequiredService<IFileStorage>();
        var images = scope.ServiceProvider.GetRequiredService<IImageProcessor>();
        var now = DateTimeOffset.UtcNow;

        var seeds = new (Guid AccountId, string Category, string Title, string Description, long PriceCents, ListingCondition Condition, bool AcceptsTrade, Dictionary<string, string> Attributes, string District, double Lat, double Lng, SKColor Primary, SKColor Accent)[]
        {
            (Users[3].Id, "Celulares e eletrônicos", "Notebook Ultrafino 14 pol 16GB RAM", "Notebook muito bem conservado, bateria durando mais de 6 horas, acompanha carregador original.", 245000, ListingCondition.LikeNew, true, new() { ["marca"] = "Lenovo", ["armazenamento"] = "512 GB" }, "Jardim América", -22.3150, -49.0650, new SKColor(0x1E, 0x3A, 0x8A), new SKColor(0x3B, 0x82, 0xF6)),
            (Users[2].Id, "Móveis", "Mesa de jantar madeira maciça 6 lugares", "Mesa retangular em madeira maciça sem riscos, retirada no Centro de Cidade Exemplo.", 119000, ListingCondition.Used, false, new(), "Centro", -22.3205, -49.0702, new SKColor(0x92, 0x40, 0x0E), new SKColor(0xD9, 0x77, 0x06)),
            (Users[3].Id, "Esportes e lazer", "Bicicleta aro 29 freio a disco 21 marchas", "Bicicleta revisada recentemente, pneus novos e quadro em alumínio tamanho M.", 98000, ListingCondition.LikeNew, true, new(), "Vila Nova", -22.3380, -49.0850, new SKColor(0x06, 0x5F, 0x46), new SKColor(0x10, 0xB9, 0x81)),
        };

        foreach (var seed in seeds)
        {
            if (!categories.TryGetValue(seed.Category, out var cat))
            {
                cat = categories.Values.First();
            }

            var rootId = cat.ParentId ?? cat.Id;
            var draft = new ListingDraft(
                cat.Id,
                rootId,
                seed.Title,
                seed.Description,
                seed.PriceCents,
                seed.Condition,
                seed.AcceptsTrade,
                seed.Attributes,
                SimulatedMaps.CityName,
                SimulatedMaps.State,
                seed.District,
                seed.Lat,
                seed.Lng);

            var listing = Listing.CreateDraft(seed.AccountId, draft, now).Value;
            var pngBytes = RenderDemoPng(800, 600, seed.Primary, seed.Accent);
            var processed = images.Process(pngBytes, 600)!;
            var photoId = Guid.CreateVersion7();
            var hash = Convert.ToHexStringLower(SHA256.HashData(processed.Original));
            var key = $"public/listings/{listing.Id:N}/{photoId:N}.jpg";
            var thumbKey = $"public/listings/{listing.Id:N}/{photoId:N}_thumb.jpg";
            await files.PutAsync(key, new MemoryStream(processed.Original), processed.ContentType, cancellationToken);
            await files.PutAsync(thumbKey, new MemoryStream(processed.Thumbnail), "image/jpeg", cancellationToken);
            listing.AddPhoto(new ListingPhoto(photoId, key, thumbKey, hash, 0), now);
            listing.ApproveAndPublish(now);
            listing.ClearDomainEvents();
            listingsDb.Listings.Add(listing);
        }

        await listingsDb.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Demo: {Count} anúncios publicados no Desapega", seeds.Length);
    }

    private static Guid G(string suffix) => Guid.Parse($"01938c4e-0000-7000-8000-0000{suffix}");
}
