using System.Globalization;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Catalog.Contracts;
using Mawi.Market.Modules.Catalog.Domain;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.Modules.Taxonomy.Contracts;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;
using Microsoft.Extensions.Logging;

namespace Mawi.Market.Modules.Catalog.Application;

// ---------- Portas ----------

/// <summary>Leituras e escritas do catálogo. As do vendedor passam pelo filtro de dono; as "Any" leem qualquer loja.</summary>
public interface ICatalogStore
{
    Task<IReadOnlyList<Item>> ItemsOfAnyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    Task<IReadOnlyList<OptionGroup>> GroupsOfAnyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    Task<Item?> GetItemAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<Item>> ListItemsAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<MenuSection>> ListSectionsAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<OptionGroup>> ListGroupsAsync(CancellationToken cancellationToken);

    Task<OptionGroup?> GetGroupAsync(Guid id, CancellationToken cancellationToken);

    Task<MenuSection?> GetSectionAsync(Guid id, CancellationToken cancellationToken);

    Task<(IReadOnlyList<MenuSection> Sections, IReadOnlyList<Item> Items, IReadOnlyList<OptionGroup> Groups)> MenuOfAnyAsync(Guid sellerId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Item>> ItemsOfAnyInCategoriesAsync(IReadOnlyCollection<Guid> categoryIds, Guid? sellerId, CancellationToken cancellationToken);

    Task<bool> AnyItemInCategoriesAsync(IReadOnlyCollection<Guid> categoryIds, CancellationToken cancellationToken);

    void Add(Item item);

    void Add(MenuSection section);

    void Add(OptionGroup group);

    void Remove(Item item);

    void Remove(MenuSection section);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

// ---------- DTOs ----------

public sealed record SizeDto(Guid? Id, string Name, long PriceCents);

public sealed record OptionDto(Guid? Id, string Name, long PriceCents, Dictionary<string, long>? PriceBySize, bool Active = true);

public sealed record OptionGroupDto(Guid Id, string Name, int Min, int Max, IReadOnlyList<OptionDto> Options);

public sealed record SectionDto(Guid Id, string Name, int Position);

public sealed record ItemDto(
    Guid Id,
    Guid SectionId,
    Guid CategoryId,
    string Name,
    string? Description,
    long PriceCents,
    IReadOnlyList<SizeDto> Sizes,
    IReadOnlyList<Guid> OptionGroupIds,
    IReadOnlyDictionary<string, string> Attributes,
    string Status,
    string? BlockReason,
    string? AvailableFrom,
    string? AvailableTo,
    bool AllowsHalfAndHalf,
    int Position,
    IReadOnlyList<PhotoDto> Photos);

/// <summary>Foto: URLs relativas à API (o cliente prefixa com o endereço dela).</summary>
public sealed record PhotoDto(Guid Id, string Url, string ThumbUrl);

public sealed record SellerMenuDto(IReadOnlyList<SectionDto> Sections, IReadOnlyList<ItemDto> Items, IReadOnlyList<OptionGroupDto> OptionGroups);

/// <summary>Corpo de criação/edição do item. Horários em "HH:mm".</summary>
public sealed record ItemRequest(
    Guid SectionId,
    Guid CategoryId,
    string Name,
    string? Description,
    long PriceCents,
    IReadOnlyList<SizeDto>? Sizes,
    IReadOnlyList<Guid>? OptionGroupIds,
    IReadOnlyDictionary<string, string>? Attributes,
    string? AvailableFrom,
    string? AvailableTo,
    bool AllowsHalfAndHalf);

public sealed record OptionGroupRequest(string Name, int Min, int Max, IReadOnlyList<OptionDto> Options);

public sealed record MenuLayoutRequest(IReadOnlyList<MenuSectionLayout> Sections);

/// <summary>Seção na ordem desejada; sem Id, é criada. Itens listados vão para ela nessa ordem.</summary>
public sealed record MenuSectionLayout(Guid? Id, string Name, IReadOnlyList<Guid>? ItemIds);

public sealed record PublicItemDto(
    Guid Id,
    string Name,
    string? Description,
    long PriceCents,
    IReadOnlyList<SizeDto> Sizes,
    IReadOnlyList<OptionGroupDto> OptionGroups,
    IReadOnlyDictionary<string, string> Attributes,
    bool Available,
    bool SoldOut,
    string? AvailableFrom,
    string? AvailableTo,
    bool AllowsHalfAndHalf,
    IReadOnlyList<PhotoDto> Photos);

public sealed record PublicSectionDto(Guid Id, string Name, IReadOnlyList<PublicItemDto> Items);

public sealed record PublicMenuDto(
    string SellerSlug,
    string TradeName,
    StoreStatusView Status,
    IReadOnlyList<PublicSectionDto> Sections,
    string? LogoUrl = null,
    string? LogoThumbUrl = null,
    string? CoverUrl = null,
    string? CoverThumbUrl = null);

/// <summary>Estado da loja (open, closed, paused, closed_manually) e quando muda (SPEC-SEL-002).</summary>
public sealed record StoreStatusView(string State, DateTimeOffset? Until);

public sealed record ItemRefDto(Guid Id);

internal static class CatalogMap
{
    public static string? Time(TimeOnly? t) => t?.ToString("HH:mm", CultureInfo.InvariantCulture);

    public static Result<TimeOnly?> ParseTime(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return Result.Success<TimeOnly?>(null);
        }

        return TimeOnly.TryParseExact(value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
            ? Result.Success<TimeOnly?>(t)
            : CatalogErrors.InvalidHours;
    }

    public static string Status(ItemStatus s) => s switch
    {
        ItemStatus.Draft => "draft",
        ItemStatus.Active => "active",
        ItemStatus.SoldOut => "sold_out",
        ItemStatus.Inactive => "inactive",
        _ => "blocked",
    };

    public static ItemDto Item(Item i) => new(
        i.Id, i.SectionId, i.CategoryId, i.Name, i.Description, i.PriceCents,
        i.Sizes.Select(s => new SizeDto(s.Id, s.Name, s.PriceCents)).ToList(),
        i.OptionGroupIds, i.Attributes, Status(i.Status), i.BlockReason, Time(i.AvailableFrom), Time(i.AvailableTo), i.AllowsHalfAndHalf, i.Position, Photos(i));

    public static IReadOnlyList<PhotoDto> Photos(Item i) => i.Photos.Select(p => new PhotoDto(p.Id, FileUrls.Public(p.Key), FileUrls.Public(p.ThumbKey))).ToList();

    public static OptionGroupDto Group(OptionGroup g) =>
        new(g.Id, g.Name, g.Min, g.Max, g.Options.Select(o => new OptionDto(o.Id, o.Name, o.PriceCents, o.PriceBySize, o.Active)).ToList());

    public static Result<ItemDraft> Draft(ItemRequest r)
    {
        var from = ParseTime(r.AvailableFrom);
        var to = ParseTime(r.AvailableTo);
        if (from.IsFailure || to.IsFailure)
        {
            return CatalogErrors.InvalidHours;
        }

        return new ItemDraft(
            r.SectionId, r.CategoryId, r.Name, r.Description, r.PriceCents,
            (r.Sizes ?? []).Select(s => new ItemSize(s.Id ?? Guid.Empty, s.Name ?? string.Empty, s.PriceCents)).ToList(),
            r.OptionGroupIds ?? [],
            r.Attributes ?? new Dictionary<string, string>(),
            from.Value, to.Value, r.AllowsHalfAndHalf);
    }

    /// <summary>Hora local da cidade da loja (RN-CAT-04).</summary>
    public static TimeOnly LocalTime(DateTimeOffset utcNow) =>
        TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcNow, TimeZoneInfo.FindSystemTimeZoneById(CatalogModuleInfo.PilotTimeZone)).DateTime);
}

/// <summary>Regras que o item precisa cumprir para ficar no ar (RN-CAT-01, 05, 07).</summary>
internal sealed class ItemRules(ICategoryDirectory categories, ISellerDirectory sellers)
{
    public async Task<Result<CategoryRef>> CategoryFor(Guid categoryId, CancellationToken cancellationToken)
    {
        var category = await categories.GetAsync(categoryId, cancellationToken);
        if (category is null || category.Hidden)
        {
            return CatalogErrors.CategoryNotFound;
        }

        return category.Rules.Prohibited ? CatalogErrors.CategoryProhibited : category;
    }

    /// <summary>Atributos obrigatórios preenchidos e valores coerentes com o tipo (RN-TAX-03).</summary>
    public static bool AttributesOk(Item item, CategoryRef category) => AttributesOk(item.Attributes, category);

    public static bool AttributesOk(IReadOnlyDictionary<string, string> attributes, CategoryRef category)
    {
        foreach (var attribute in category.Attributes)
        {
            var has = attributes.TryGetValue(attribute.Key, out var value) && !string.IsNullOrWhiteSpace(value);
            if (!has)
            {
                if (attribute.Required)
                {
                    return false;
                }

                continue;
            }

            var ok = attribute.Type switch
            {
                "number" => decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out _),
                "boolean" => value is "true" or "false",
                "list" => attribute.Options.Contains(value!),
                _ => value!.Length <= 120,
            };
            if (!ok)
            {
                return false;
            }
        }

        // Chave que a categoria não conhece não é guardada como atributo.
        return attributes.Keys.All(k => category.Attributes.Any(a => a.Key == k));
    }

    /// <summary>Licença que falta para a categoria (CA-CAT-04), ou nula se a loja tem todas válidas.</summary>
    public async Task<string?> MissingLicense(Guid sellerId, CategoryRef category, CancellationToken cancellationToken)
    {
        foreach (var license in category.Rules.RequiredLicenses)
        {
            if (!await sellers.HasValidLicenseAsync(sellerId, license, cancellationToken))
            {
                return license;
            }
        }

        return null;
    }

    public static Error LicenseRequired => Error.Validation("sellers.license_required", "A loja precisa de licença válida para essa categoria.");
}

internal static class Roles
{
    public static readonly Error Forbidden = Error.Forbidden("sellers.role_forbidden", "Seu papel na loja não permite essa ação.");

    public static async Task<bool> CanEdit(ISellerDirectory sellers, ICurrentUser user, Guid sellerId, CancellationToken cancellationToken) =>
        user.UserId is { } accountId && await sellers.CanEditStoreAsync(sellerId, accountId, cancellationToken);
}

// ---------- Portal: itens ----------

public sealed record GetSellerMenuQuery : IQuery<SellerMenuDto>;

internal sealed class GetSellerMenuHandler(ICatalogStore store) : IQueryHandler<GetSellerMenuQuery, SellerMenuDto>
{
    public async Task<Result<SellerMenuDto>> Handle(GetSellerMenuQuery request, CancellationToken cancellationToken)
    {
        var sections = await store.ListSectionsAsync(cancellationToken);
        var items = await store.ListItemsAsync(cancellationToken);
        var groups = await store.ListGroupsAsync(cancellationToken);
        return new SellerMenuDto(
            sections.OrderBy(s => s.Position).Select(s => new SectionDto(s.Id, s.Name, s.Position)).ToList(),
            items.OrderBy(i => i.Position).ThenBy(i => i.Name).Select(CatalogMap.Item).ToList(),
            groups.OrderBy(g => g.Name).Select(CatalogMap.Group).ToList());
    }
}

public sealed record CreateItemCommand(ItemRequest Body) : ICommand<ItemRefDto>;

internal sealed class CreateItemHandler(ICatalogStore store, ISellerContext context, ICurrentUser user, ISellerDirectory sellers, ItemRules rules)
    : ICommandHandler<CreateItemCommand, ItemRefDto>
{
    public async Task<Result<ItemRefDto>> Handle(CreateItemCommand request, CancellationToken cancellationToken)
    {
        var sellerId = context.RequireSellerId();
        if (!await Roles.CanEdit(sellers, user, sellerId, cancellationToken))
        {
            return Roles.Forbidden;
        }

        var draft = CatalogMap.Draft(request.Body);
        if (draft.IsFailure)
        {
            return draft.Error;
        }

        var check = await ItemChecks.References(store, rules, draft.Value, cancellationToken);
        if (check.IsFailure)
        {
            return check.Error;
        }

        var position = (await store.ListItemsAsync(cancellationToken)).Where(i => i.SectionId == draft.Value.SectionId).Select(i => i.Position + 1).DefaultIfEmpty(0).Max();
        var created = Item.Create(sellerId, draft.Value, position);
        if (created.IsFailure)
        {
            return created.Error;
        }

        store.Add(created.Value);
        await store.SaveChangesAsync(cancellationToken);
        return new ItemRefDto(created.Value.Id);
    }
}

internal static class ItemChecks
{
    /// <summary>Seção e grupos são da loja; categoria existe, visível e não proibida (RN-CAT-07).</summary>
    public static async Task<Result<CategoryRef>> References(ICatalogStore store, ItemRules rules, ItemDraft draft, CancellationToken cancellationToken)
    {
        if (await store.GetSectionAsync(draft.SectionId, cancellationToken) is null)
        {
            return CatalogErrors.SectionNotFound;
        }

        foreach (var groupId in draft.OptionGroupIds.Distinct())
        {
            if (await store.GetGroupAsync(groupId, cancellationToken) is null)
            {
                return CatalogErrors.GroupNotFound;
            }
        }

        return await rules.CategoryFor(draft.CategoryId, cancellationToken);
    }

    /// <summary>Tudo que precisa valer para o item ficar no ar (RN-CAT-01, 05).</summary>
    public static async Task<Result> Publishable(Item item, CategoryRef category, ItemRules rules, CancellationToken cancellationToken)
    {
        if (!ItemRules.AttributesOk(item, category))
        {
            return CatalogErrors.AttributesMissing;
        }

        return await rules.MissingLicense(item.SellerId, category, cancellationToken) is null ? Result.Success() : ItemRules.LicenseRequired;
    }
}

public sealed record UpdateItemCommand(Guid Id, ItemRequest Body) : ICommand;

internal sealed class UpdateItemHandler(ICatalogStore store, ISellerContext context, ICurrentUser user, ISellerDirectory sellers, ItemRules rules) : ICommandHandler<UpdateItemCommand>
{
    public async Task<Result> Handle(UpdateItemCommand request, CancellationToken cancellationToken)
    {
        if (!await Roles.CanEdit(sellers, user, context.RequireSellerId(), cancellationToken))
        {
            return Roles.Forbidden;
        }

        var item = await store.GetItemAsync(request.Id, cancellationToken);
        if (item is null)
        {
            return CatalogErrors.ItemNotFound;
        }

        var draft = CatalogMap.Draft(request.Body);
        if (draft.IsFailure)
        {
            return draft.Error;
        }

        var category = await ItemChecks.References(store, rules, draft.Value, cancellationToken);
        if (category.IsFailure)
        {
            return category.Error;
        }

        var updated = item.Update(draft.Value);
        if (updated.IsFailure)
        {
            return updated;
        }

        // Item no ar continua tendo de cumprir as regras (ex.: trocou para "Gás de cozinha" sem licença).
        if (item.IsListed)
        {
            var publishable = await ItemChecks.Publishable(item, category.Value, rules, cancellationToken);
            if (publishable.IsFailure)
            {
                return publishable;
            }
        }

        await store.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

public sealed record PublishItemCommand(Guid Id) : ICommand;

internal sealed class PublishItemHandler(ICatalogStore store, ISellerContext context, ICurrentUser user, ISellerDirectory sellers, ItemRules rules) : ICommandHandler<PublishItemCommand>
{
    public async Task<Result> Handle(PublishItemCommand request, CancellationToken cancellationToken)
    {
        if (!await Roles.CanEdit(sellers, user, context.RequireSellerId(), cancellationToken))
        {
            return Roles.Forbidden;
        }

        var item = await store.GetItemAsync(request.Id, cancellationToken);
        if (item is null)
        {
            return CatalogErrors.ItemNotFound;
        }

        var category = await rules.CategoryFor(item.CategoryId, cancellationToken);
        if (category.IsFailure)
        {
            return category.Error;
        }

        var publishable = await ItemChecks.Publishable(item, category.Value, rules, cancellationToken);
        if (publishable.IsFailure)
        {
            return publishable;
        }

        item.Publish();
        await store.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

public sealed record DeactivateItemCommand(Guid Id) : ICommand;

internal sealed class DeactivateItemHandler(ICatalogStore store, ISellerContext context, ICurrentUser user, ISellerDirectory sellers) : ICommandHandler<DeactivateItemCommand>
{
    public async Task<Result> Handle(DeactivateItemCommand request, CancellationToken cancellationToken)
    {
        if (!await Roles.CanEdit(sellers, user, context.RequireSellerId(), cancellationToken))
        {
            return Roles.Forbidden;
        }

        var item = await store.GetItemAsync(request.Id, cancellationToken);
        if (item is null)
        {
            return CatalogErrors.ItemNotFound;
        }

        item.Deactivate();
        await store.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

/// <summary>Esgotar/reativar: qualquer membro da loja, inclusive atendente (CA-CAT-05).</summary>
public sealed record SetItemSoldOutCommand(Guid Id, bool SoldOut) : ICommand;

internal sealed class SetItemSoldOutHandler(ICatalogStore store) : ICommandHandler<SetItemSoldOutCommand>
{
    public async Task<Result> Handle(SetItemSoldOutCommand request, CancellationToken cancellationToken)
    {
        var item = await store.GetItemAsync(request.Id, cancellationToken);
        if (item is null)
        {
            return CatalogErrors.ItemNotFound;
        }

        var set = item.SetSoldOut(request.SoldOut);
        if (set.IsFailure)
        {
            return set;
        }

        await store.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

public sealed record DeleteItemCommand(Guid Id) : ICommand;

internal sealed class DeleteItemHandler(ICatalogStore store, ISellerContext context, ICurrentUser user, ISellerDirectory sellers, IFileStorage files) : ICommandHandler<DeleteItemCommand>
{
    public async Task<Result> Handle(DeleteItemCommand request, CancellationToken cancellationToken)
    {
        if (!await Roles.CanEdit(sellers, user, context.RequireSellerId(), cancellationToken))
        {
            return Roles.Forbidden;
        }

        var item = await store.GetItemAsync(request.Id, cancellationToken);
        if (item is null)
        {
            return CatalogErrors.ItemNotFound;
        }

        store.Remove(item);
        await store.SaveChangesAsync(cancellationToken);
        foreach (var photo in item.Photos)
        {
            await files.DeleteAsync(photo.Key, cancellationToken);
            await files.DeleteAsync(photo.ThumbKey, cancellationToken);
        }

        return Result.Success();
    }
}

/// <summary>Foto do item (SPEC-CAT-001 UploadPhoto): valida decodificando, guarda original e miniatura de 400 px no S3.</summary>
public sealed record UploadItemPhotoCommand(Guid ItemId, byte[] Bytes) : ICommand<ItemDto>;

internal sealed class UploadItemPhotoHandler(ICatalogStore store, ISellerContext context, ICurrentUser user, ISellerDirectory sellers, IFileStorage files, IImageProcessor images)
    : ICommandHandler<UploadItemPhotoCommand, ItemDto>
{
    public async Task<Result<ItemDto>> Handle(UploadItemPhotoCommand request, CancellationToken cancellationToken)
    {
        var sellerId = context.RequireSellerId();
        if (!await Roles.CanEdit(sellers, user, sellerId, cancellationToken))
        {
            return Roles.Forbidden;
        }

        var item = await store.GetItemAsync(request.ItemId, cancellationToken);
        if (item is null)
        {
            return CatalogErrors.ItemNotFound;
        }

        if (item.Photos.Count >= Item.MaxPhotos)
        {
            return CatalogErrors.PhotosLimit;
        }

        var image = request.Bytes.Length <= FileKinds.MaxImageBytes ? images.Process(request.Bytes, 400) : null;
        if (image is null)
        {
            return CatalogErrors.PhotoInvalid;
        }

        var id = Guid.CreateVersion7();
        var extension = image.ContentType switch { "image/png" => "png", "image/webp" => "webp", _ => "jpg" };
        var photo = new ItemPhoto(id, $"public/catalog/{sellerId:N}/{item.Id:N}/{id:N}.{extension}", $"public/catalog/{sellerId:N}/{item.Id:N}/{id:N}_thumb.jpg");
        await files.PutAsync(photo.Key, new MemoryStream(image.Original), image.ContentType, cancellationToken);
        await files.PutAsync(photo.ThumbKey, new MemoryStream(image.Thumbnail), "image/jpeg", cancellationToken);
        var added = item.AddPhoto(photo);
        if (added.IsFailure)
        {
            return added.Error;
        }

        await store.SaveChangesAsync(cancellationToken);
        return CatalogMap.Item(item);
    }
}

public sealed record DeleteItemPhotoCommand(Guid ItemId, Guid PhotoId) : ICommand;

internal sealed class DeleteItemPhotoHandler(ICatalogStore store, ISellerContext context, ICurrentUser user, ISellerDirectory sellers, IFileStorage files) : ICommandHandler<DeleteItemPhotoCommand>
{
    public async Task<Result> Handle(DeleteItemPhotoCommand request, CancellationToken cancellationToken)
    {
        if (!await Roles.CanEdit(sellers, user, context.RequireSellerId(), cancellationToken))
        {
            return Roles.Forbidden;
        }

        var item = await store.GetItemAsync(request.ItemId, cancellationToken);
        if (item is null)
        {
            return CatalogErrors.ItemNotFound;
        }

        var removed = item.RemovePhoto(request.PhotoId);
        if (removed.IsFailure)
        {
            return removed.Error;
        }

        await store.SaveChangesAsync(cancellationToken);
        await files.DeleteAsync(removed.Value.Key, cancellationToken);
        await files.DeleteAsync(removed.Value.ThumbKey, cancellationToken);
        return Result.Success();
    }
}

// ---------- Portal: seções e grupos ----------

/// <summary>Grava seções (nome e ordem) e a posição dos itens em cada uma.</summary>
public sealed record SetMenuLayoutCommand(MenuLayoutRequest Body) : ICommand;

internal sealed class SetMenuLayoutHandler(ICatalogStore store, ISellerContext context, ICurrentUser user, ISellerDirectory sellers) : ICommandHandler<SetMenuLayoutCommand>
{
    public async Task<Result> Handle(SetMenuLayoutCommand request, CancellationToken cancellationToken)
    {
        var sellerId = context.RequireSellerId();
        if (!await Roles.CanEdit(sellers, user, sellerId, cancellationToken))
        {
            return Roles.Forbidden;
        }

        var sections = (await store.ListSectionsAsync(cancellationToken)).ToDictionary(s => s.Id);
        var items = (await store.ListItemsAsync(cancellationToken)).ToDictionary(i => i.Id);
        var kept = new HashSet<Guid>();
        var layout = request.Body.Sections ?? [];
        for (var position = 0; position < layout.Count; position++)
        {
            var entry = layout[position];
            MenuSection section;
            if (entry.Id is { } id)
            {
                if (!sections.TryGetValue(id, out section!))
                {
                    return CatalogErrors.SectionNotFound;
                }

                var renamed = section.Rename(entry.Name);
                if (renamed.IsFailure)
                {
                    return renamed;
                }

                section.Reposition(position);
            }
            else
            {
                var created = MenuSection.Create(sellerId, entry.Name, position);
                if (created.IsFailure)
                {
                    return created.Error;
                }

                section = created.Value;
                store.Add(section);
            }

            kept.Add(section.Id);
            var itemIds = entry.ItemIds ?? [];
            for (var i = 0; i < itemIds.Count; i++)
            {
                if (!items.TryGetValue(itemIds[i], out var item))
                {
                    return CatalogErrors.ItemNotFound;
                }

                item.MoveTo(section.Id, i);
            }
        }

        foreach (var removed in sections.Values.Where(s => !kept.Contains(s.Id)))
        {
            if (items.Values.Any(i => i.SectionId == removed.Id))
            {
                return CatalogErrors.SectionNotEmpty;
            }

            store.Remove(removed);
        }

        await store.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

public sealed record UpsertOptionGroupCommand(Guid? Id, OptionGroupRequest Body) : ICommand<OptionGroupDto>;

internal sealed class UpsertOptionGroupHandler(ICatalogStore store, ISellerContext context, ICurrentUser user, ISellerDirectory sellers)
    : ICommandHandler<UpsertOptionGroupCommand, OptionGroupDto>
{
    public async Task<Result<OptionGroupDto>> Handle(UpsertOptionGroupCommand request, CancellationToken cancellationToken)
    {
        var sellerId = context.RequireSellerId();
        if (!await Roles.CanEdit(sellers, user, sellerId, cancellationToken))
        {
            return Roles.Forbidden;
        }

        var body = request.Body;
        var options = (body.Options ?? []).Select(o => new OptionChoice(o.Id ?? Guid.Empty, o.Name ?? string.Empty, o.PriceCents, o.PriceBySize, o.Active)).ToList();
        OptionGroup group;
        if (request.Id is { } id)
        {
            group = (await store.GetGroupAsync(id, cancellationToken))!;
            if (group is null)
            {
                return CatalogErrors.GroupNotFound;
            }

            var updated = group.Update(body.Name, body.Min, body.Max, options);
            if (updated.IsFailure)
            {
                return updated.Error;
            }
        }
        else
        {
            var created = OptionGroup.Create(sellerId, body.Name, body.Min, body.Max, options);
            if (created.IsFailure)
            {
                return created.Error;
            }

            group = created.Value;
            store.Add(group);
        }

        await store.SaveChangesAsync(cancellationToken);
        return CatalogMap.Group(group);
    }
}

// ---------- Público ----------

/// <summary>Cardápio da loja para o consumidor. Esgotado aparece marcado (CA-CAT-02); loja fechada deixa tudo indisponível (CA-SEL2-01).</summary>
public sealed record GetPublicMenuQuery(string Slug) : IQuery<PublicMenuDto>;

internal sealed class GetPublicMenuHandler(ICatalogStore store, ISellerDirectory sellers, IStoreAvailability availability, IClock clock) : IQueryHandler<GetPublicMenuQuery, PublicMenuDto>
{
    public async Task<Result<PublicMenuDto>> Handle(GetPublicMenuQuery request, CancellationToken cancellationToken)
    {
        var seller = await sellers.FindVisibleBySlugAsync(request.Slug, cancellationToken);
        if (seller is null)
        {
            return Error.NotFound("sellers.not_found", "Loja não encontrada.");
        }

        var (sections, items, groups) = await store.MenuOfAnyAsync(seller.Id, cancellationToken);
        var byId = groups.ToDictionary(g => g.Id);
        var now = CatalogMap.LocalTime(clock.UtcNow);

        // RN-CAT-04: só loja aberta vende; o estado vem do horário/pausa da loja (SPEC-SEL-002).
        var status = await availability.GetStatusAsync(seller.Id, cancellationToken);
        var storeOpen = status.IsOpen;
        return new PublicMenuDto(
            seller.Slug,
            seller.TradeName,
            new StoreStatusView(status.State, status.Until),
            sections.OrderBy(s => s.Position)
                .Select(s => new PublicSectionDto(
                    s.Id,
                    s.Name,
                    items.Where(i => i.SectionId == s.Id && i.IsListed).OrderBy(i => i.Position).ThenBy(i => i.Name)
                        .Select(i => new PublicItemDto(
                            i.Id, i.Name, i.Description, i.PriceCents,
                            i.Sizes.Select(z => new SizeDto(z.Id, z.Name, z.PriceCents)).ToList(),
                            i.OptionGroupIds.Where(byId.ContainsKey).Select(g => byId[g]).Select(g => CatalogMap.Group(g) with { Options = CatalogMap.Group(g).Options.Where(o => o.Active).ToList() }).ToList(),
                            i.Attributes,
                            i.IsAvailableAt(now, storeOpen),
                            i.Status == ItemStatus.SoldOut,
                            CatalogMap.Time(i.AvailableFrom),
                            CatalogMap.Time(i.AvailableTo),
                            i.AllowsHalfAndHalf,
                            CatalogMap.Photos(i)))
                        .ToList()))
                .Where(s => s.Items.Count > 0)
                .ToList(),
            seller.LogoUrl,
            seller.LogoThumbUrl,
            seller.CoverUrl,
            seller.CoverThumbUrl);
    }
}

// ---------- Eventos ----------

/// <summary>CA-SEL-02 / RN-CAT-05 / RN-MKT-03: licença venceu → itens e produtos das categorias que a exigem saem do ar.</summary>
internal sealed class BlockItemsOnLicenseExpired(ICatalogStore store, IRetailCatalogStore retail, ICategoryDirectory categories, ISellerContextSetter scope, IClock clock, ILogger<BlockItemsOnLicenseExpired> logger)
    : IIntegrationEventHandler<LicenseExpiredIntegrationEvent>
{
    public async Task Handle(LicenseExpiredIntegrationEvent integrationEvent, CancellationToken cancellationToken)
    {
        var (_, items, _) = await store.MenuOfAnyAsync(integrationEvent.StoreId, cancellationToken);
        var products = await retail.ProductsOfAnyAsync(integrationEvent.StoreId, cancellationToken);
        var blocked = 0;
        var now = clock.UtcNow;

        foreach (var group in items.Where(i => i.IsListed).GroupBy(i => i.CategoryId))
        {
            var category = await categories.GetAsync(group.Key, cancellationToken);
            if (category is not null && category.Rules.RequiredLicenses.Contains(integrationEvent.LicenseType))
            {
                blocked += group.Count(i => i.Block("license_required"));
            }
        }

        foreach (var group in products.Where(p => p.IsListed).GroupBy(p => p.CategoryId))
        {
            var category = await categories.GetAsync(group.Key, cancellationToken);
            if (category is not null && category.Rules.RequiredLicenses.Contains(integrationEvent.LicenseType))
            {
                blocked += group.Count(p => p.Block("license_required", now));
            }
        }

        // Grava como a própria loja (a proteção de dono do banco exige o vendedor no contexto).
        scope.SetSeller(integrationEvent.StoreId);
        try
        {
            await store.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            scope.Clear();
        }

        logger.LogInformation("Licença {License} vencida na loja {Seller}: {Count} itens/produtos fora do ar", integrationEvent.LicenseType, integrationEvent.StoreId, blocked);
    }
}

/// <summary>RN-TAX-04 / RN-MKT-03: regra de categoria mudou → reavalia itens e produtos dessas categorias em todas as lojas.</summary>
internal sealed class ReevaluateItemsOnRulesChanged(ICatalogStore store, IRetailCatalogStore retail, ICategoryDirectory categories, ISellerDirectory sellers, ISellerContextSetter scope, IClock clock, ILogger<ReevaluateItemsOnRulesChanged> logger)
    : IIntegrationEventHandler<CategoryRulesChangedIntegrationEvent>
{
    public async Task Handle(CategoryRulesChangedIntegrationEvent integrationEvent, CancellationToken cancellationToken)
    {
        var items = await store.ItemsOfAnyInCategoriesAsync(integrationEvent.CategoryIds, null, cancellationToken);
        var products = await retail.ProductsOfAnyInCategoriesAsync(integrationEvent.CategoryIds, null, cancellationToken);
        var rulesByCategory = new Dictionary<Guid, CategoryRef?>();
        foreach (var categoryId in items.Select(i => i.CategoryId).Concat(products.Select(p => p.CategoryId)).Distinct())
        {
            rulesByCategory[categoryId] = await categories.GetAsync(categoryId, cancellationToken);
        }

        int blocked = 0, restored = 0;
        var rules = new ItemRules(categories, sellers);
        var now = clock.UtcNow;
        var sellerIds = items.Select(i => i.SellerId).Concat(products.Select(p => p.SellerId)).Distinct();

        // Loja por loja: cada gravação acontece com o vendedor dono no contexto.
        foreach (var sellerId in sellerIds)
        {
            foreach (var item in items.Where(i => i.SellerId == sellerId))
            {
                if (rulesByCategory[item.CategoryId] is not { } category)
                {
                    continue;
                }

                var reason = category.Rules.Prohibited ? "category_prohibited"
                    : await rules.MissingLicense(item.SellerId, category, cancellationToken) is not null ? "license_required"
                    : null;
                if (reason is not null)
                {
                    blocked += item.Block(reason) ? 1 : 0;
                }
                else if (item.Status == ItemStatus.Blocked && item.BlockReason is "category_prohibited" or "license_required")
                {
                    restored += item.Unblock() ? 1 : 0;
                }
            }

            foreach (var product in products.Where(p => p.SellerId == sellerId))
            {
                if (rulesByCategory[product.CategoryId] is not { } category)
                {
                    continue;
                }

                var reason = category.Rules.Prohibited ? "category_prohibited"
                    : await rules.MissingLicense(product.SellerId, category, cancellationToken) is not null ? "license_required"
                    : null;
                if (reason is not null)
                {
                    blocked += product.Block(reason, now) ? 1 : 0;
                }
                else if (product.Status == ItemStatus.Blocked && product.BlockReason is "category_prohibited" or "license_required")
                {
                    restored += product.Unblock(now) ? 1 : 0;
                }
            }

            scope.SetSeller(sellerId);
            try
            {
                await store.SaveChangesAsync(cancellationToken);
            }
            finally
            {
                scope.Clear();
            }
        }

        logger.LogInformation("Regras de {Count} categorias mudaram: {Blocked} itens/produtos fora do ar, {Restored} de volta", integrationEvent.CategoryIds.Count, blocked, restored);
    }
}

/// <summary>Para a exclusão de categoria virar ocultação quando há itens ou produtos (RN-TAX-05).</summary>
internal sealed class CatalogCategoryUsage(ICatalogStore store, IRetailCatalogStore retail) : ICategoryUsage
{
    public async Task<bool> IsInUseAsync(IReadOnlyCollection<Guid> categoryIds, CancellationToken cancellationToken) =>
        await store.AnyItemInCategoriesAsync(categoryIds, cancellationToken)
        || await retail.AnyProductInCategoriesAsync(categoryIds, cancellationToken);
}

/// <summary>Implementação de <see cref="IMenuPricing"/>: o checkout nunca confia no preço do app (RN-ORD-02, SPEC-CAT-002).</summary>
internal sealed class MenuPricing(ICatalogStore store, IRetailCatalogStore retail, ICategoryDirectory categories, IClock clock) : IMenuPricing
{
    public async Task<Result<IReadOnlyList<PricedLine>>> PriceAsync(IReadOnlyList<PriceLineRequest> lines, bool storeOpen, CancellationToken cancellationToken)
    {
        var ids = lines.Select(l => l.ItemId).Concat(lines.Where(l => l.SecondFlavorId is not null).Select(l => l.SecondFlavorId!.Value)).Distinct().ToList();
        var items = (await store.ItemsOfAnyAsync(ids, cancellationToken)).ToDictionary(i => i.Id);
        var missingIds = ids.Where(id => !items.ContainsKey(id)).ToList();
        var products = missingIds.Count > 0
            ? (await retail.ProductsOfAnyByIdsAsync(missingIds, cancellationToken)).ToDictionary(p => p.Id)
            : new Dictionary<Guid, Product>();

        var groupIds = items.Values.SelectMany(i => i.OptionGroupIds).Distinct().ToList();
        var groups = groupIds.Count > 0 ? (await store.GroupsOfAnyAsync(groupIds, cancellationToken)).ToDictionary(g => g.Id) : new Dictionary<Guid, OptionGroup>();
        var utcNow = clock.UtcNow;
        var now = CatalogMap.LocalTime(utcNow);
        var result = new List<PricedLine>();
        var ages = new Dictionary<Guid, int?>();

        foreach (var line in lines)
        {
            if (items.TryGetValue(line.ItemId, out var item))
            {
                if (!item.IsListed)
                {
                    return CatalogErrors.ItemUnavailable;
                }

                Item? second = null;
                if (line.SecondFlavorId is { } secondId && (!items.TryGetValue(secondId, out second) || !second.IsListed))
                {
                    return CatalogErrors.ItemUnavailable;
                }

                var price = PriceCalculator.UnitPrice(item, second, new LineChoice(line.SizeId, line.OptionIds), groups, i => i.IsAvailableAt(now, storeOpen));
                if (price.IsFailure)
                {
                    return price.Error;
                }

                if (!ages.TryGetValue(item.CategoryId, out var age))
                {
                    age = (await categories.GetAsync(item.CategoryId, cancellationToken))?.Rules.MinimumAge;
                    ages[item.CategoryId] = age;
                }

                var size = item.Sizes.SingleOrDefault(s => s.Id == line.SizeId);
                var chosen = item.OptionGroupIds.Where(groups.ContainsKey).SelectMany(g => groups[g].Options)
                    .Where(o => line.OptionIds.Contains(o.Id))
                    .Select(o => new PricedOption(o.Id, o.Name, o.PriceFor(size?.Name)))
                    .ToList();
                result.Add(new PricedLine(item.Id, item.SellerId, item.CategoryId, item.Name, size?.Name, second?.Name, chosen, price.Value, item.Attributes, age));
                continue;
            }

            if (products.TryGetValue(line.ItemId, out var product))
            {
                if (!product.IsListed || !storeOpen)
                {
                    return CatalogErrors.ItemUnavailable;
                }

                var activeVariants = product.Variants.Where(v => v.Active).ToList();
                var variantId = line.VariantId ?? line.SizeId;
                var variant = variantId is { } vid
                    ? activeVariants.SingleOrDefault(v => v.Id == vid)
                    : activeVariants.Count == 1 ? activeVariants[0] : null;
                if (variant is null)
                {
                    return CatalogErrors.VariantNotFound;
                }

                if (variant.AvailableStock < Math.Max(1, line.Quantity))
                {
                    return CatalogErrors.OutOfStock;
                }

                var (effectivePrice, _) = variant.EffectivePriceAt(utcNow);
                if (!ages.TryGetValue(product.CategoryId, out var age))
                {
                    age = (await categories.GetAsync(product.CategoryId, cancellationToken))?.Rules.MinimumAge;
                    ages[product.CategoryId] = age;
                }

                result.Add(new PricedLine(
                    product.Id,
                    product.SellerId,
                    product.CategoryId,
                    product.Name,
                    variant.Name,
                    null,
                    [],
                    effectivePrice,
                    product.Attributes,
                    age,
                    variant.Id));
                continue;
            }

            return CatalogErrors.ItemUnavailable;
        }

        return result;
    }
}
