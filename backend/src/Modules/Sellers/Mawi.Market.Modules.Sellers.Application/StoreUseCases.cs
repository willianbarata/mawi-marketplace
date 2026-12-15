using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Audit.Contracts;
using Mawi.Market.Modules.Geo.Contracts;
using Mawi.Market.Modules.Sellers.Domain;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;
using Mawi.Market.SharedKernel.ValueObjects;

namespace Mawi.Market.Modules.Sellers.Application;

internal sealed record StoreAccess(Seller Seller, Membership Member);

/// <summary>Valores da trilha de auditoria (RN-AUD-02): só o que mudou, com dado sensível mascarado.</summary>
internal static class Changes
{
    public static Dictionary<string, string?> Profile(Seller s) => new()
    {
        ["tradeName"] = s.TradeName,
        ["publicPhone"] = s.PublicPhone is null ? null : Map.FormatPhone(s.PublicPhone),
        ["address"] = s.Address is { } a ? $"{a.Street}, {a.Number}{(a.Complement is null ? string.Empty : $" - {a.Complement}")} - {a.District}, {a.City}/{a.State}" : null,
    };

    /// <summary>Mantém só as chaves que mudaram. Sem mudança, as duas saem vazias.</summary>
    public static (Dictionary<string, string?> Before, Dictionary<string, string?> After) Diff(Dictionary<string, string?> before, Dictionary<string, string?> after)
    {
        var keys = before.Keys.Union(after.Keys).Where(k => before.GetValueOrDefault(k) != after.GetValueOrDefault(k)).ToList();
        return (keys.ToDictionary(k => k, k => before.GetValueOrDefault(k)), keys.ToDictionary(k => k, k => after.GetValueOrDefault(k)));
    }

    public static string? MaskPixKey(string? key) => key is null ? null : key.Length <= 4 ? "••••" : $"••••{key[^4..]}";

    public static string MaskPhone(string e164) => e164.Length <= 4 ? "••••" : $"••••-{e164[^4..]}";

    public static Dictionary<string, string?> One(string key, string? value) => new() { [key] = value };
}

internal static class Store
{
    /// <summary>
    /// Loja do cabeçalho X-Seller-Id e o papel da conta nela, lido do banco: o token pode estar até 15 min atrasado
    /// depois de uma remoção da equipe, mas a regra de papel vale na hora.
    /// </summary>
    public static async Task<Result<StoreAccess>> LoadAsync(ISellerRepository sellers, ISellerContext context, ICurrentUser user, CancellationToken cancellationToken)
    {
        var seller = context.SellerId is { } id ? await sellers.GetAsync(new SellerId(id), cancellationToken) : null;
        if (seller is null)
        {
            return SellerErrors.NotFound;
        }

        var member = user.UserId is { } accountId ? seller.MemberOf(accountId) : null;
        return member is null ? SellerErrors.RoleForbidden : new StoreAccess(seller, member);
    }

    public static Result<Address?> ParseAddress(AddressInput? input)
    {
        if (input is null)
        {
            return Result.Success<Address?>(null);
        }

        var address = Address.Create(input.ZipCode, input.Street, input.Number, input.District, input.City, input.State, input.Complement);
        return address.IsSuccess ? address.Value : address.Error;
    }

    public static Result<Phone?> ParsePhone(string? input)
    {
        if (input is null)
        {
            return Result.Success<Phone?>(null);
        }

        var phone = Phone.Create(input);
        return phone.IsSuccess ? phone.Value : SellerErrors.InvalidPhone;
    }
}

/// <summary>Cadastra a loja pelo CNPJ (RN-SEL-05, CA-SEL-03). Quem cadastra vira dono.</summary>
public sealed record CreateSellerCommand(string Cnpj) : ICommand<MySellerDto>;

internal sealed class CreateSellerHandler(ISellerRepository sellers, ISellersUnitOfWork unitOfWork, ICnpjLookup lookup, ICurrentUser user, IClock clock, IAuditTrail audit)
    : ICommandHandler<CreateSellerCommand, MySellerDto>
{
    public async Task<Result<MySellerDto>> Handle(CreateSellerCommand request, CancellationToken cancellationToken)
    {
        if (user.UserId is not { } accountId)
        {
            return SellerErrors.RoleForbidden;
        }

        var cnpj = Cnpj.Create(request.Cnpj);
        if (cnpj.IsFailure)
        {
            return cnpj.Error;
        }

        if (await sellers.CnpjExistsAsync(cnpj.Value.Value, cancellationToken))
        {
            return SellerErrors.CnpjInUse;
        }

        var found = await lookup.LookupAsync(cnpj.Value, cancellationToken);
        if (found is null)
        {
            return SellerErrors.CnpjNotFound;
        }

        var created = Seller.Create(cnpj.Value, found.Company, accountId, clock.UtcNow);
        if (created.IsFailure)
        {
            return created.Error;
        }

        var seller = created.Value;
        var owner = seller.MemberOf(accountId)!;
        var phone = found.Phone is not null && Phone.Create(found.Phone) is { IsSuccess: true } p ? p.Value : null;
        seller.UpdateProfile(owner, null, phone, found.Address);
        sellers.Add(seller);
        audit.Record(new AuditChange(seller.Id.Value, "seller", seller.Id.Value, "seller.created", After: new Dictionary<string, string?> { ["cnpj"] = seller.Cnpj, ["legalName"] = seller.LegalName }));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new MySellerDto(seller.Id.Value, seller.TradeName, Map.Status(seller.Status), Map.Role(owner.Role));
    }
}

public sealed record ListMySellersQuery : IQuery<IReadOnlyList<MySellerDto>>;

internal sealed class ListMySellersHandler(ISellerRepository sellers, ICurrentUser user) : IQueryHandler<ListMySellersQuery, IReadOnlyList<MySellerDto>>
{
    public async Task<Result<IReadOnlyList<MySellerDto>>> Handle(ListMySellersQuery request, CancellationToken cancellationToken)
    {
        if (user.UserId is not { } accountId)
        {
            return Array.Empty<MySellerDto>();
        }

        var list = await sellers.ListForAccountAsync(accountId, cancellationToken);
        return list.Select(s => new MySellerDto(s.Id.Value, s.TradeName, Map.Status(s.Status), Map.Role(s.MemberOf(accountId)!.Role)))
            .OrderBy(s => s.TradeName)
            .ToList();
    }
}

public sealed record GetSellerProfileQuery : IQuery<SellerProfileDto>;

internal sealed class GetSellerProfileHandler(ISellerRepository sellers, ISellerContext context, ICurrentUser user)
    : IQueryHandler<GetSellerProfileQuery, SellerProfileDto>
{
    public async Task<Result<SellerProfileDto>> Handle(GetSellerProfileQuery request, CancellationToken cancellationToken)
    {
        var access = await Store.LoadAsync(sellers, context, user, cancellationToken);
        return access.IsFailure ? access.Error : Map.Profile(access.Value.Seller, access.Value.Member);
    }
}

public sealed record UpdateSellerProfileCommand(string? TradeName, string? PublicPhone, AddressInput? Address) : ICommand;

internal sealed class UpdateSellerProfileHandler(ISellerRepository sellers, ISellersUnitOfWork unitOfWork, ISellerContext context, ICurrentUser user, IAuditTrail audit)
    : ICommandHandler<UpdateSellerProfileCommand>
{
    public async Task<Result> Handle(UpdateSellerProfileCommand request, CancellationToken cancellationToken)
    {
        var access = await Store.LoadAsync(sellers, context, user, cancellationToken);
        if (access.IsFailure)
        {
            return access.Error;
        }

        var phone = Store.ParsePhone(request.PublicPhone);
        if (phone.IsFailure)
        {
            return phone.Error;
        }

        var address = Store.ParseAddress(request.Address);
        if (address.IsFailure)
        {
            return address.Error;
        }

        var seller = access.Value.Seller;
        var before = Changes.Profile(seller);
        var updated = seller.UpdateProfile(access.Value.Member, request.TradeName, phone.Value, address.Value);
        if (updated.IsFailure)
        {
            return updated;
        }

        var (was, now) = Changes.Diff(before, Changes.Profile(seller));
        if (now.Count > 0)
        {
            audit.Record(new AuditChange(seller.Id.Value, "seller", seller.Id.Value, "seller.profile_updated", was, now));
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

/// <summary>Dados de recebimento: só o dono (CA-SEL-05).</summary>
public sealed record SetPayoutCommand(string PixKey) : ICommand;

internal sealed class SetPayoutHandler(ISellerRepository sellers, ISellersUnitOfWork unitOfWork, ISellerContext context, ICurrentUser user, IAuditTrail audit)
    : ICommandHandler<SetPayoutCommand>
{
    public async Task<Result> Handle(SetPayoutCommand request, CancellationToken cancellationToken)
    {
        var access = await Store.LoadAsync(sellers, context, user, cancellationToken);
        if (access.IsFailure)
        {
            return access.Error;
        }

        var seller = access.Value.Seller;
        var before = Changes.MaskPixKey(seller.PayoutPixKey);
        var set = seller.SetPayout(access.Value.Member, request.PixKey ?? string.Empty);
        if (set.IsFailure)
        {
            return set;
        }

        audit.Record(new AuditChange(seller.Id.Value, "seller", seller.Id.Value, "seller.payout_changed", Changes.One("pixKey", before), Changes.One("pixKey", Changes.MaskPixKey(seller.PayoutPixKey))));

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

public sealed record SubmitSellerCommand : ICommand;

internal sealed class SubmitSellerHandler(ISellerRepository sellers, ISellersUnitOfWork unitOfWork, ISellerContext context, ICurrentUser user, IClock clock, IAuditTrail audit)
    : ICommandHandler<SubmitSellerCommand>
{
    public async Task<Result> Handle(SubmitSellerCommand request, CancellationToken cancellationToken)
    {
        var access = await Store.LoadAsync(sellers, context, user, cancellationToken);
        if (access.IsFailure)
        {
            return access.Error;
        }

        var submitted = access.Value.Seller.Submit(access.Value.Member, clock.UtcNow);
        if (submitted.IsFailure)
        {
            return submitted;
        }

        var id = access.Value.Seller.Id.Value;
        audit.Record(new AuditChange(id, "seller", id, "seller.submitted"));

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

/// <summary>Vitrine pública: só loja aprovada (RN-SEL-04) numa cidade aberta (RN-SEL-08, RN-GEO-03) — CA-SEL-04.</summary>
public sealed record GetPublicSellerQuery(string Slug) : IQuery<PublicSellerDto>;

internal sealed class GetPublicSellerHandler(ISellerRepository sellers, ICityDirectory cities, IClock clock) : IQueryHandler<GetPublicSellerQuery, PublicSellerDto>
{
    public async Task<Result<PublicSellerDto>> Handle(GetPublicSellerQuery request, CancellationToken cancellationToken)
    {
        var seller = await sellers.FindBySlugAsync(request.Slug, cancellationToken);
        if (seller is not { IsApproved: true, Address: { } address })
        {
            return SellerErrors.NotFound;
        }

        if (await cities.FindByNameAsync(address.City, address.State, cancellationToken) is not { IsOpen: true })
        {
            return SellerErrors.NotFound;
        }

        return new PublicSellerDto(
            seller.Slug,
            seller.TradeName,
            seller.PublicPhone is null ? null : Map.FormatPhone(seller.PublicPhone),
            seller.Address?.District,
            seller.Address?.City,
            seller.Address?.State,
            Hours.Status(seller.StatusAt(clock.UtcNow, Hours.Zone)),
            Hours.ToDto(seller.OpeningHours));
    }
}
