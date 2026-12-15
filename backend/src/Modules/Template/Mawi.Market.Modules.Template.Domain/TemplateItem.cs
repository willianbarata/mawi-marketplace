using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Modules.Template.Domain;

public readonly record struct TemplateItemId(Guid Value)
{
    public static TemplateItemId New() => new(Ids.New());

    public override string ToString() => Value.ToString();
}

public sealed record TemplateItemCreated(TemplateItemId ItemId, Guid SellerId, string Name) : DomainEvent;

/// <summary>
/// Agregado de exemplo, de um vendedor. Copie este módulo ao criar um bounded context novo.
/// Dinheiro sempre em centavos (docs/11-convencoes.md §1).
/// </summary>
public sealed class TemplateItem : AggregateRoot<TemplateItemId>, IOwnedBySeller
{
    public const int NameMaxLength = 120;

    private TemplateItem()
    {
    }

    private TemplateItem(TemplateItemId id, Guid sellerId, string name, long priceCents)
        : base(id)
    {
        SellerId = sellerId;
        Name = name;
        PriceCents = priceCents;
    }

    public Guid SellerId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public long PriceCents { get; private set; }

    public static Result<TemplateItem> Create(Guid sellerId, string name, long priceCents)
    {
        if (sellerId == Guid.Empty)
        {
            throw new ArgumentException("Vendedor obrigatório.", nameof(sellerId));
        }

        var validation = Validate(name, priceCents);
        if (validation.IsFailure)
        {
            return validation.Error;
        }

        var item = new TemplateItem(TemplateItemId.New(), sellerId, name.Trim(), priceCents);
        item.Raise(new TemplateItemCreated(item.Id, sellerId, item.Name));
        return item;
    }

    public Result Update(string name, long priceCents)
    {
        var validation = Validate(name, priceCents);
        if (validation.IsFailure)
        {
            return validation;
        }

        Name = name.Trim();
        PriceCents = priceCents;
        return Result.Success();
    }

    private static Result Validate(string name, long priceCents)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > NameMaxLength)
        {
            return TemplateItemErrors.InvalidName;
        }

        return priceCents < 0 ? TemplateItemErrors.NegativePrice : Result.Success();
    }
}

public static class TemplateItemErrors
{
    public static readonly Error InvalidName = Error.Validation("template.item.invalid_name", $"O nome é obrigatório e deve ter até {TemplateItem.NameMaxLength} caracteres.");
    public static readonly Error NegativePrice = Error.Validation("template.item.negative_price", "O preço não pode ser negativo.");
    public static readonly Error NotFound = Error.NotFound("template.item.not_found", "Item não encontrado.");
    public static readonly Error NameDuplicated = Error.Conflict("template.item.name_duplicated", "Você já tem um item com este nome.");
}

public interface ITemplateItemRepository
{
    Task<TemplateItem?> GetAsync(TemplateItemId id, CancellationToken cancellationToken);

    Task<bool> NameExistsAsync(string name, TemplateItemId? exceptId, CancellationToken cancellationToken);

    void Add(TemplateItem item);

    void Remove(TemplateItem item);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}
