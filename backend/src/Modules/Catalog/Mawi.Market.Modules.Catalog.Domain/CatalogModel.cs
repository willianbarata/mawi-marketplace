using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Modules.Catalog.Domain;

public static class CatalogErrors
{
    public static readonly Error ItemNotFound = Error.NotFound("catalog.item_not_found", "Item não encontrado.");
    public static readonly Error SectionNotFound = Error.NotFound("catalog.section_not_found", "Seção do cardápio não encontrada.");
    public static readonly Error GroupNotFound = Error.NotFound("catalog.option_group_not_found", "Grupo de complementos não encontrado.");
    public static readonly Error CategoryNotFound = Error.Validation("catalog.category_invalid", "Categoria inexistente ou oculta.");
    public static readonly Error CategoryProhibited = Error.Validation("catalog.category_prohibited", "Essa categoria não aceita itens na plataforma.");
    public static readonly Error PhotosLimit = Error.Validation("catalog.photos_limit", "Cada item aceita até 5 fotos.");
    public static readonly Error PhotoInvalid = Error.Validation("catalog.photo_invalid", "Envie uma foto JPEG, PNG ou WebP de até 5 MB.");
    public static readonly Error PhotoNotFound = Error.NotFound("catalog.photo_not_found", "Foto não encontrada.");
    public static readonly Error AttributesMissing = Error.Validation("catalog.attributes_invalid", "Preencha os atributos obrigatórios da categoria com valores válidos.");
    public static readonly Error InvalidItem = Error.Validation("catalog.item_invalid", "Item inválido: nome de 2 a 80 caracteres, descrição até 500 e preço maior que zero.");
    public static readonly Error InvalidSizes = Error.Validation("catalog.sizes_invalid", "Tamanhos com nome único e preço maior que zero (até 10).");
    public static readonly Error InvalidHours = Error.Validation("catalog.hours_invalid", "Horário do item: informe início e fim (HH:mm).");
    public static readonly Error InvalidGroup = Error.Validation("catalog.option_group_invalid", "Grupo inválido: nome, mínimo ≤ máximo, máximo ≥ 1 e opções com nome e preço ≥ 0.");
    public static readonly Error InvalidSection = Error.Validation("catalog.section_invalid", "Seção com nome de 2 a 60 caracteres.");
    public static readonly Error SectionNotEmpty = Error.Conflict("catalog.section_not_empty", "Mova os itens antes de remover a seção.");
    public static readonly Error OptionsOutOfRange = Error.Validation("catalog.options_out_of_range", "Quantidade de complementos fora do mínimo/máximo do grupo.");
    public static readonly Error ItemUnavailable = Error.Validation("catalog.item_unavailable", "Item indisponível no momento.");
    public static readonly Error SizeInvalid = Error.Validation("catalog.size_invalid", "Escolha um tamanho válido.");
    public static readonly Error FlavorsInvalid = Error.Validation("catalog.flavors_invalid", "Meio a meio: até 2 sabores da mesma seção, ambos com o tamanho escolhido.");
    public static readonly Error StatusTransition = Error.Conflict("catalog.status_invalid", "Essa mudança de status não é possível agora.");

    // Catálogo de varejo (SPEC-CAT-002).
    public static readonly Error ProductNotFound = Error.NotFound("catalog.product_not_found", "Produto não encontrado.");
    public static readonly Error VariantNotFound = Error.NotFound("catalog.variant_not_found", "Variação do produto não encontrada.");
    public static readonly Error InvalidProduct = Error.Validation("catalog.product_invalid", "Produto inválido: nome de 2 a 120 caracteres, descrição até 2.000, peso e dimensões maiores que zero e de 1 a 50 variações.");
    public static readonly Error InvalidVariant = Error.Validation("catalog.variant_invalid", "Variação inválida: SKU de 2 a 60 caracteres, nome de 1 a 80, código de barras válido (8/12/13/14 dígitos), preço maior que zero e estoque não negativo.");
    public static readonly Error SkuDuplicate = Error.Conflict("catalog.sku_duplicate", "Já existe uma variação com este SKU nesta loja.");
    public static readonly Error OutOfStock = Error.Conflict("catalog.out_of_stock", "Produto esgotado ou sem estoque suficiente.");
    public static readonly Error StockBelowReserved = Error.Conflict("catalog.stock_below_reserved", "O estoque físico não pode ficar menor que a quantidade já reservada em pedidos.");
    public static readonly Error PromoPriceInvalid = Error.Validation("catalog.promo_price_invalid", "Promoção inválida: informe preço promocional menor que o regular, vigência válida e sem elevar o preço regular acima do menor praticado nos últimos 30 dias.");
    public static readonly Error ProductHasReservations = Error.Conflict("catalog.product_has_reservations", "Não é possível excluir um produto ou variação com estoque reservado em pedidos.");
    public static readonly Error CategoryWrongVertical = Error.Validation("catalog.category_wrong_vertical", "Escolha uma categoria da vertical Lojas.");
    public static readonly Error ImportFileInvalid = Error.Validation("catalog.import_file_invalid", "Envie uma planilha CSV ou XLSX válida (até 5 MB e 1.000 linhas).");
    public static readonly Error ImportTooManyRows = Error.Validation("catalog.import_too_many_rows", "A planilha excede o limite de 1.000 linhas por importação.");
}

public enum ItemStatus
{
    Draft = 0,
    Active = 1,
    SoldOut = 2,
    Inactive = 3,
    Blocked = 4,
}

public sealed record ItemSize(Guid Id, string Name, long PriceCents);

public sealed record OptionChoice(Guid Id, string Name, long PriceCents, Dictionary<string, long>? PriceBySize, bool Active)
{
    /// <summary>RN-CAT-03: complemento pode ter preço por tamanho (ex.: borda na pizza grande).</summary>
    public long PriceFor(string? sizeName) =>
        sizeName is not null && PriceBySize is not null && PriceBySize.TryGetValue(sizeName, out var bySize) ? bySize : PriceCents;
}

/// <summary>Seção do cardápio da loja ("Pizzas", "Bebidas").</summary>
public sealed class MenuSection : AggregateRoot<Guid>, IOwnedBySeller
{
    private MenuSection()
    {
    }

    private MenuSection(Guid id)
        : base(id)
    {
    }

    public Guid SellerId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public int Position { get; private set; }

    public static Result<MenuSection> Create(Guid sellerId, string name, int position)
    {
        var section = new MenuSection(Ids.New()) { SellerId = sellerId, Position = position };
        var renamed = section.Rename(name);
        return renamed.IsFailure ? renamed.Error : section;
    }

    public Result Rename(string name)
    {
        name = name?.Trim() ?? string.Empty;
        if (name.Length is < 2 or > 60)
        {
            return CatalogErrors.InvalidSection;
        }

        Name = name;
        return Result.Success();
    }

    public void Reposition(int position) => Position = position;
}

/// <summary>Grupo de complementos reaproveitável (RN-CAT-02): "Escolha a borda", mín. 0, máx. 1.</summary>
public sealed class OptionGroup : AggregateRoot<Guid>, IOwnedBySeller
{
    public const int MaxOptions = 50;

    private OptionGroup()
    {
    }

    private OptionGroup(Guid id)
        : base(id)
    {
    }

    public Guid SellerId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public int Min { get; private set; }

    public int Max { get; private set; }

    public List<OptionChoice> Options { get; private set; } = [];

    public static Result<OptionGroup> Create(Guid sellerId, string name, int min, int max, IReadOnlyList<OptionChoice> options)
    {
        var group = new OptionGroup(Ids.New()) { SellerId = sellerId };
        var set = group.Update(name, min, max, options);
        return set.IsFailure ? set.Error : group;
    }

    public Result Update(string name, int min, int max, IReadOnlyList<OptionChoice> options)
    {
        name = name?.Trim() ?? string.Empty;
        if (name.Length is < 2 or > 60 || min < 0 || max < 1 || min > max || options.Count is 0 or > MaxOptions
            || options.Any(o => o.Name.Trim().Length is < 1 or > 60 || o.PriceCents < 0 || (o.PriceBySize?.Values.Any(v => v < 0) ?? false))
            || options.Where(o => o.Id != Guid.Empty).Select(o => o.Id).Distinct().Count() != options.Count(o => o.Id != Guid.Empty)
            || min > options.Count(o => o.Active))
        {
            return CatalogErrors.InvalidGroup;
        }

        Name = name;
        Min = min;
        Max = max;
        Options = [.. options.Select(o => o with { Name = o.Name.Trim(), Id = o.Id == Guid.Empty ? Ids.New() : o.Id })];
        return Result.Success();
    }
}

/// <summary>Dados editáveis do item (RN-CAT-01..03).</summary>
public sealed record ItemDraft(
    Guid SectionId,
    Guid CategoryId,
    string Name,
    string? Description,
    long PriceCents,
    IReadOnlyList<ItemSize> Sizes,
    IReadOnlyList<Guid> OptionGroupIds,
    IReadOnlyDictionary<string, string> Attributes,
    TimeOnly? AvailableFrom,
    TimeOnly? AvailableTo,
    bool AllowsHalfAndHalf);

/// <summary>Item do cardápio (raiz, de um vendedor). Dinheiro em centavos.</summary>
/// <summary>Foto do item no S3: original e miniatura (RN-CAT-01).</summary>
public sealed record ItemPhoto(Guid Id, string Key, string ThumbKey);

public sealed class Item : AggregateRoot<Guid>, IOwnedBySeller
{
    public const int MaxPhotos = 5;

    private Item()
    {
    }

    private Item(Guid id)
        : base(id)
    {
    }

    public Guid SellerId { get; private set; }

    public Guid SectionId { get; private set; }

    public Guid CategoryId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public string? Description { get; private set; }

    /// <summary>Preço sem tamanhos; com tamanhos, o menor deles ("a partir de").</summary>
    public long PriceCents { get; private set; }

    public List<ItemSize> Sizes { get; private set; } = [];

    public List<Guid> OptionGroupIds { get; private set; } = [];

    public Dictionary<string, string> Attributes { get; private set; } = [];

    public ItemStatus Status { get; private set; }

    /// <summary>Motivo do bloqueio por regra (license_required, category_prohibited).</summary>
    public string? BlockReason { get; private set; }

    public TimeOnly? AvailableFrom { get; private set; }

    public TimeOnly? AvailableTo { get; private set; }

    public bool AllowsHalfAndHalf { get; private set; }

    public int Position { get; private set; }

    /// <summary>A primeira é a capa.</summary>
    public List<ItemPhoto> Photos { get; private set; } = [];

    public Result AddPhoto(ItemPhoto photo)
    {
        if (Photos.Count >= MaxPhotos)
        {
            return CatalogErrors.PhotosLimit;
        }

        Photos = [.. Photos, photo];
        return Result.Success();
    }

    public Result<ItemPhoto> RemovePhoto(Guid photoId)
    {
        var photo = Photos.SingleOrDefault(p => p.Id == photoId);
        if (photo is null)
        {
            return CatalogErrors.PhotoNotFound;
        }

        Photos = Photos.Where(p => p.Id != photoId).ToList();
        return photo;
    }

    public static Result<Item> Create(Guid sellerId, ItemDraft draft, int position)
    {
        var item = new Item(Ids.New()) { SellerId = sellerId, Position = position, Status = ItemStatus.Draft };
        var set = item.Update(draft);
        return set.IsFailure ? set.Error : item;
    }

    public Result Update(ItemDraft draft)
    {
        var name = draft.Name?.Trim() ?? string.Empty;
        var description = string.IsNullOrWhiteSpace(draft.Description) ? null : draft.Description.Trim();
        var sizes = (draft.Sizes ?? []).Select(s => s with { Name = s.Name.Trim(), Id = s.Id == Guid.Empty ? Ids.New() : s.Id }).ToList();
        if (name.Length is < 2 or > 80 || description?.Length > 500 || (sizes.Count == 0 && draft.PriceCents <= 0))
        {
            return CatalogErrors.InvalidItem;
        }

        if (sizes.Count > 10 || sizes.Any(s => s.Name.Length is < 1 or > 30 || s.PriceCents <= 0)
            || sizes.Select(s => s.Name.ToUpperInvariant()).Distinct().Count() != sizes.Count)
        {
            return CatalogErrors.InvalidSizes;
        }

        if (draft.AvailableFrom.HasValue != draft.AvailableTo.HasValue)
        {
            return CatalogErrors.InvalidHours;
        }

        SectionId = draft.SectionId;
        CategoryId = draft.CategoryId;
        Name = name;
        Description = description;
        Sizes = sizes;
        PriceCents = sizes.Count > 0 ? sizes.Min(s => s.PriceCents) : draft.PriceCents;
        OptionGroupIds = [.. (draft.OptionGroupIds ?? []).Distinct()];
        Attributes = (draft.Attributes ?? new Dictionary<string, string>()).ToDictionary(a => a.Key, a => a.Value.Trim());
        AvailableFrom = draft.AvailableFrom;
        AvailableTo = draft.AvailableTo;
        AllowsHalfAndHalf = draft.AllowsHalfAndHalf;
        return Result.Success();
    }

    public void MoveTo(Guid sectionId, int position)
    {
        SectionId = sectionId;
        Position = position;
    }

    /// <summary>Publica (rascunho, inativo ou bloqueado). As regras da categoria são conferidas antes, na aplicação.</summary>
    public Result Publish()
    {
        if (Status is ItemStatus.Active or ItemStatus.SoldOut)
        {
            return Result.Success();
        }

        Status = ItemStatus.Active;
        BlockReason = null;
        return Result.Success();
    }

    public Result SetSoldOut(bool soldOut)
    {
        switch (soldOut, Status)
        {
            case (true, ItemStatus.Active):
                Status = ItemStatus.SoldOut;
                return Result.Success();
            case (false, ItemStatus.SoldOut):
                Status = ItemStatus.Active;
                return Result.Success();
            case (true, ItemStatus.SoldOut) or (false, ItemStatus.Active):
                return Result.Success();
            default:
                return CatalogErrors.StatusTransition;
        }
    }

    public void Deactivate()
    {
        Status = ItemStatus.Inactive;
        BlockReason = null;
    }

    /// <summary>RN-CAT-05 / RN-TAX-04: sai do ar por regra (licença vencida, categoria proibida).</summary>
    public bool Block(string reason)
    {
        if (Status is not (ItemStatus.Active or ItemStatus.SoldOut))
        {
            return false;
        }

        Status = ItemStatus.Blocked;
        BlockReason = reason;
        return true;
    }

    /// <summary>A regra voltou a ser cumprida: o item bloqueado volta ao ar.</summary>
    public bool Unblock()
    {
        if (Status != ItemStatus.Blocked)
        {
            return false;
        }

        Status = ItemStatus.Active;
        BlockReason = null;
        return true;
    }

    public bool IsListed => Status is ItemStatus.Active or ItemStatus.SoldOut;

    /// <summary>RN-CAT-04: loja aberta, item ativo, não esgotado e dentro do horário do item (hora local da cidade).</summary>
    public bool IsAvailableAt(TimeOnly localTime, bool storeOpen) =>
        storeOpen && Status == ItemStatus.Active && WithinHours(localTime);

    public bool WithinHours(TimeOnly localTime)
    {
        if (AvailableFrom is not { } from || AvailableTo is not { } to)
        {
            return true;
        }

        // Até 11:00 vale 11:00:59? Não: o limite é o minuto exato (CA-CAT-03: 11:01 já não está disponível).
        var time = new TimeOnly(localTime.Hour, localTime.Minute);
        return from <= to ? time >= from && time <= to : time >= from || time <= to;
    }

    public long PriceFor(ItemSize? size) => size?.PriceCents ?? PriceCents;
}

/// <summary>Escolha do consumidor para uma linha do pedido (o carrinho e o checkout são da F2).</summary>
public sealed record LineChoice(Guid? SizeId, IReadOnlyCollection<Guid> OptionIds);

/// <summary>
/// Preço da linha (RN-CAT-02, 03, 06, 09), usado no cardápio e, na F2, no checkout. O servidor sempre recalcula:
/// o preço exibido é o cobrado.
/// </summary>
public static class PriceCalculator
{
    /// <summary>Preço unitário em centavos. <paramref name="secondFlavor"/> é a outra metade (pizza meio a meio).</summary>
    public static Result<long> UnitPrice(
        Item item,
        Item? secondFlavor,
        LineChoice choice,
        IReadOnlyDictionary<Guid, OptionGroup> groups,
        Func<Item, bool> isAvailable)
    {
        if (!isAvailable(item) || (secondFlavor is not null && !isAvailable(secondFlavor)))
        {
            return CatalogErrors.ItemUnavailable;
        }

        ItemSize? size = null;
        if (item.Sizes.Count > 0)
        {
            size = item.Sizes.SingleOrDefault(s => s.Id == choice.SizeId);
            if (size is null)
            {
                return CatalogErrors.SizeInvalid;
            }
        }
        else if (choice.SizeId is not null)
        {
            return CatalogErrors.SizeInvalid;
        }

        var basePrice = item.PriceFor(size);
        if (secondFlavor is not null)
        {
            if (!item.AllowsHalfAndHalf || !secondFlavor.AllowsHalfAndHalf || secondFlavor.SectionId != item.SectionId || secondFlavor.SellerId != item.SellerId)
            {
                return CatalogErrors.FlavorsInvalid;
            }

            ItemSize? otherSize = null;
            if (size is not null && (otherSize = secondFlavor.Sizes.SingleOrDefault(s => string.Equals(s.Name, size.Name, StringComparison.OrdinalIgnoreCase))) is null)
            {
                return CatalogErrors.FlavorsInvalid;
            }

            // RN-CAT-09: meio a meio cobra o maior preço entre os sabores.
            basePrice = Math.Max(basePrice, secondFlavor.PriceFor(otherSize));
        }

        var selected = choice.OptionIds?.ToHashSet() ?? [];
        var total = basePrice;
        var used = new HashSet<Guid>();
        foreach (var groupId in item.OptionGroupIds)
        {
            if (!groups.TryGetValue(groupId, out var group))
            {
                continue;
            }

            var picked = group.Options.Where(o => o.Active && selected.Contains(o.Id)).ToList();
            if (picked.Count < group.Min || picked.Count > group.Max)
            {
                return CatalogErrors.OptionsOutOfRange;
            }

            foreach (var option in picked)
            {
                used.Add(option.Id);
                total += option.PriceFor(size?.Name);
            }
        }

        // Opção que não pertence a nenhum grupo do item (ou inativa) também é recusada.
        return selected.All(used.Contains) ? total : CatalogErrors.OptionsOutOfRange;
    }
}
