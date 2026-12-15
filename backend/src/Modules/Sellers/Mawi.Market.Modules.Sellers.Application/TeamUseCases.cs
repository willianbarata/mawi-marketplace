using FluentValidation;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Identity.Contracts;
using Mawi.Market.Modules.Audit.Contracts;
using Mawi.Market.Modules.Sellers.Domain;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;
using Mawi.Market.SharedKernel.ValueObjects;

namespace Mawi.Market.Modules.Sellers.Application;

internal static class TeamErrors
{
    public static readonly Error InvalidRole = Error.Validation("sellers.role_invalid", "Papel desconhecido.");
}

public sealed record ListMembersQuery : IQuery<IReadOnlyList<MemberDto>>;

internal sealed class ListMembersHandler(ISellerRepository sellers, ISellerContext context, ICurrentUser user, IAccountDirectory accounts)
    : IQueryHandler<ListMembersQuery, IReadOnlyList<MemberDto>>
{
    public async Task<Result<IReadOnlyList<MemberDto>>> Handle(ListMembersQuery request, CancellationToken cancellationToken)
    {
        var access = await Store.LoadAsync(sellers, context, user, cancellationToken);
        if (access.IsFailure)
        {
            return access.Error;
        }

        if (!access.Value.Member.Role.CanEditStore())
        {
            return SellerErrors.RoleForbidden;
        }

        var members = access.Value.Seller.Members;
        var summaries = (await accounts.GetSummariesAsync(members.Select(m => m.AccountId).ToArray(), cancellationToken))
            .ToDictionary(s => s.AccountId);
        return members
            .OrderBy(m => m.Role).ThenBy(m => m.JoinedAt)
            .Select(m =>
            {
                var summary = summaries.GetValueOrDefault(m.AccountId);
                return new MemberDto(m.AccountId, summary?.Name, summary?.MaskedPhone, Map.Role(m.Role), m.JoinedAt);
            })
            .ToList();
    }
}

public sealed record ChangeMemberRoleCommand(Guid AccountId, string Role) : ICommand;

internal sealed class ChangeMemberRoleHandler(ISellerRepository sellers, ISellersUnitOfWork unitOfWork, ISellerContext context, ICurrentUser user, IAuditTrail audit)
    : ICommandHandler<ChangeMemberRoleCommand>
{
    public async Task<Result> Handle(ChangeMemberRoleCommand request, CancellationToken cancellationToken)
    {
        if (Map.ParseRole(request.Role) is not { } role)
        {
            return TeamErrors.InvalidRole;
        }

        var access = await Store.LoadAsync(sellers, context, user, cancellationToken);
        if (access.IsFailure)
        {
            return access.Error;
        }

        var seller = access.Value.Seller;
        var before = seller.MemberOf(request.AccountId)?.Role;
        var changed = seller.ChangeRole(access.Value.Member, request.AccountId, role);
        if (changed.IsFailure)
        {
            return changed;
        }

        audit.Record(new AuditChange(
            seller.Id.Value, "member", request.AccountId, "member.role_changed", Changes.One("role", before is { } r ? Map.Role(r) : null), Changes.One("role", Map.Role(role))));

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

public sealed record RemoveMemberCommand(Guid AccountId) : ICommand;

internal sealed class RemoveMemberHandler(ISellerRepository sellers, ISellersUnitOfWork unitOfWork, ISellerContext context, ICurrentUser user, IAuditTrail audit)
    : ICommandHandler<RemoveMemberCommand>
{
    public async Task<Result> Handle(RemoveMemberCommand request, CancellationToken cancellationToken)
    {
        var access = await Store.LoadAsync(sellers, context, user, cancellationToken);
        if (access.IsFailure)
        {
            return access.Error;
        }

        var seller = access.Value.Seller;
        var before = seller.MemberOf(request.AccountId)?.Role;
        var removed = seller.RemoveMember(access.Value.Member, request.AccountId);
        if (removed.IsFailure)
        {
            return removed;
        }

        audit.Record(new AuditChange(seller.Id.Value, "member", request.AccountId, "member.removed", Changes.One("role", before is { } r ? Map.Role(r) : null)));

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

public sealed record ListInvitationsQuery : IQuery<IReadOnlyList<InvitationDto>>;

internal sealed class ListInvitationsHandler(ISellerRepository sellers, ISellerContext context, ICurrentUser user, IClock clock)
    : IQueryHandler<ListInvitationsQuery, IReadOnlyList<InvitationDto>>
{
    public async Task<Result<IReadOnlyList<InvitationDto>>> Handle(ListInvitationsQuery request, CancellationToken cancellationToken)
    {
        var access = await Store.LoadAsync(sellers, context, user, cancellationToken);
        if (access.IsFailure)
        {
            return access.Error;
        }

        if (!access.Value.Member.Role.CanEditStore())
        {
            return SellerErrors.RoleForbidden;
        }

        var now = clock.UtcNow;
        return access.Value.Seller.Invitations.Where(i => i.IsOpen(now))
            .OrderBy(i => i.CreatedAt)
            .Select(i => new InvitationDto(i.Id, Map.FormatPhone(i.Phone), Map.Role(i.Role), i.ExpiresAt))
            .ToList();
    }
}

public sealed record InviteMemberCommand(string Phone, string Role) : ICommand<InvitationDto>;

internal sealed class InviteMemberHandler(ISellerRepository sellers, ISellersUnitOfWork unitOfWork, ISellerContext context, ICurrentUser user, IClock clock, IAuditTrail audit)
    : ICommandHandler<InviteMemberCommand, InvitationDto>
{
    public async Task<Result<InvitationDto>> Handle(InviteMemberCommand request, CancellationToken cancellationToken)
    {
        if (Map.ParseRole(request.Role) is not { } role)
        {
            return TeamErrors.InvalidRole;
        }

        var phone = Phone.Create(request.Phone);
        if (phone.IsFailure || !phone.Value.IsMobile)
        {
            return SellerErrors.InvalidPhone;
        }

        var access = await Store.LoadAsync(sellers, context, user, cancellationToken);
        if (access.IsFailure)
        {
            return access.Error;
        }

        var invited = access.Value.Seller.Invite(access.Value.Member, phone.Value, role, clock.UtcNow);
        if (invited.IsFailure)
        {
            return invited.Error;
        }

        audit.Record(new AuditChange(
            access.Value.Seller.Id.Value,
            "invitation",
            invited.Value.Id,
            "member.invited",
            After: new Dictionary<string, string?> { ["phone"] = Changes.MaskPhone(invited.Value.Phone), ["role"] = Map.Role(role) }));

        await unitOfWork.SaveChangesAsync(cancellationToken);
        var i = invited.Value;
        return new InvitationDto(i.Id, Map.FormatPhone(i.Phone), Map.Role(i.Role), i.ExpiresAt);
    }
}

public sealed record RevokeInvitationCommand(Guid InvitationId) : ICommand;

internal sealed class RevokeInvitationHandler(ISellerRepository sellers, ISellersUnitOfWork unitOfWork, ISellerContext context, ICurrentUser user, IClock clock, IAuditTrail audit)
    : ICommandHandler<RevokeInvitationCommand>
{
    public async Task<Result> Handle(RevokeInvitationCommand request, CancellationToken cancellationToken)
    {
        var access = await Store.LoadAsync(sellers, context, user, cancellationToken);
        if (access.IsFailure)
        {
            return access.Error;
        }

        var revoked = access.Value.Seller.RevokeInvitation(access.Value.Member, request.InvitationId, clock.UtcNow);
        if (revoked.IsFailure)
        {
            return revoked;
        }

        audit.Record(new AuditChange(access.Value.Seller.Id.Value, "invitation", request.InvitationId, "member.invitation_revoked"));

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

/// <summary>Convites abertos para o telefone da conta logada.</summary>
public sealed record ListMyInvitationsQuery : IQuery<IReadOnlyList<MyInvitationDto>>;

internal sealed class ListMyInvitationsHandler(ISellerRepository sellers, ICurrentUser user, IAccountDirectory accounts, IClock clock)
    : IQueryHandler<ListMyInvitationsQuery, IReadOnlyList<MyInvitationDto>>
{
    public async Task<Result<IReadOnlyList<MyInvitationDto>>> Handle(ListMyInvitationsQuery request, CancellationToken cancellationToken)
    {
        var phone = user.UserId is { } id ? await accounts.GetPhoneAsync(id, cancellationToken) : null;
        if (phone is null)
        {
            return Array.Empty<MyInvitationDto>();
        }

        var now = clock.UtcNow;
        var list = await sellers.ListWithOpenInvitationsAsync(phone, now, cancellationToken);
        return list
            .SelectMany(s => s.Invitations
                .Where(i => i.Phone == phone && i.IsOpen(now))
                .Select(i => new MyInvitationDto(i.Id, s.Id.Value, s.TradeName, Map.Role(i.Role), i.ExpiresAt)))
            .ToList();
    }
}

/// <summary>Aceita o convite: vira membro com o papel do convite (CA-SEL-06).</summary>
public sealed record AcceptInvitationCommand(Guid InvitationId) : ICommand;

internal sealed class AcceptInvitationHandler(ISellerRepository sellers, ISellersUnitOfWork unitOfWork, ICurrentUser user, IAccountDirectory accounts, IClock clock, IAuditTrail audit)
    : ICommandHandler<AcceptInvitationCommand>
{
    public async Task<Result> Handle(AcceptInvitationCommand request, CancellationToken cancellationToken)
    {
        if (user.UserId is not { } accountId || await accounts.GetPhoneAsync(accountId, cancellationToken) is not { } phone)
        {
            return SellerErrors.InvitationNotFound;
        }

        var now = clock.UtcNow;
        var seller = (await sellers.ListWithOpenInvitationsAsync(phone, now, cancellationToken))
            .SingleOrDefault(s => s.Invitations.Any(i => i.Id == request.InvitationId));
        if (seller is null)
        {
            return SellerErrors.InvitationNotFound;
        }

        var accepted = seller.Accept(request.InvitationId, accountId, phone, now);
        if (accepted.IsFailure)
        {
            return accepted;
        }

        var joined = seller.MemberOf(accountId);
        audit.Record(new AuditChange(seller.Id.Value, "member", accountId, "member.joined", After: Changes.One("role", joined is null ? null : Map.Role(joined.Role))));

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

public sealed record ListLicensesQuery : IQuery<IReadOnlyList<LicenseDto>>;

internal sealed class ListLicensesHandler(ISellerRepository sellers, ISellerContext context, ICurrentUser user)
    : IQueryHandler<ListLicensesQuery, IReadOnlyList<LicenseDto>>
{
    public async Task<Result<IReadOnlyList<LicenseDto>>> Handle(ListLicensesQuery request, CancellationToken cancellationToken)
    {
        var access = await Store.LoadAsync(sellers, context, user, cancellationToken);
        if (access.IsFailure)
        {
            return access.Error;
        }

        // Documentos e licenças só para dono e gerente (§6.7).
        if (!access.Value.Member.Role.CanEditStore())
        {
            return SellerErrors.RoleForbidden;
        }

        return access.Value.Seller.Licenses.OrderBy(l => l.ValidUntil).Select(Map.License).ToList();
    }
}

public sealed record AddLicenseCommand(string Type, string Number, DateOnly ValidUntil) : ICommand<LicenseDto>;

internal sealed class AddLicenseValidator : AbstractValidator<AddLicenseCommand>
{
    public AddLicenseValidator()
    {
        RuleFor(x => x.Type).NotEmpty().WithMessage("Escolha o tipo de licença.");
        RuleFor(x => x.Number).NotEmpty().WithMessage("Informe o número da licença.").MaximumLength(60);
    }
}

internal sealed class AddLicenseHandler(ISellerRepository sellers, ISellersUnitOfWork unitOfWork, ISellerContext context, ICurrentUser user, IClock clock, IAuditTrail audit)
    : ICommandHandler<AddLicenseCommand, LicenseDto>
{
    public async Task<Result<LicenseDto>> Handle(AddLicenseCommand request, CancellationToken cancellationToken)
    {
        var access = await Store.LoadAsync(sellers, context, user, cancellationToken);
        if (access.IsFailure)
        {
            return access.Error;
        }

        var now = clock.UtcNow;
        var added = access.Value.Seller.AddLicense(access.Value.Member, request.Type, request.Number, request.ValidUntil, LocalDate.Today(now), now);
        if (added.IsFailure)
        {
            return added.Error;
        }

        audit.Record(new AuditChange(
            access.Value.Seller.Id.Value,
            "license",
            added.Value.Id,
            "license.added",
            After: new Dictionary<string, string?> { ["type"] = added.Value.Type, ["number"] = added.Value.Number, ["validUntil"] = added.Value.ValidUntil.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) }));

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Map.License(added.Value);
    }
}

/// <summary>Documento da licença (SPEC-SEL-001 §6.4): PDF, JPEG ou PNG de até 10 MB, conferido pelo conteúdo. Só dono/gerente.</summary>
public sealed record UploadLicenseDocumentCommand(Guid LicenseId, byte[] Bytes) : ICommand<LicenseDto>;

internal sealed class UploadLicenseDocumentHandler(ISellerRepository sellers, ISellersUnitOfWork unitOfWork, ISellerContext context, ICurrentUser user, IClock clock, IAuditTrail audit, IFileStorage files)
    : ICommandHandler<UploadLicenseDocumentCommand, LicenseDto>
{
    public async Task<Result<LicenseDto>> Handle(UploadLicenseDocumentCommand request, CancellationToken cancellationToken)
    {
        var access = await Store.LoadAsync(sellers, context, user, cancellationToken);
        if (access.IsFailure)
        {
            return access.Error;
        }

        var contentType = request.Bytes.Length <= FileKinds.MaxDocumentBytes ? FileKinds.DocumentType(request.Bytes) : null;
        if (contentType is null)
        {
            return Error.Validation("sellers.document_invalid", "Envie o documento em PDF, JPEG ou PNG de até 10 MB.");
        }

        var seller = access.Value.Seller;
        var extension = contentType switch { "application/pdf" => "pdf", "image/png" => "png", _ => "jpg" };
        var key = $"private/sellers/{seller.Id.Value:N}/licenses/{request.LicenseId:N}/{Guid.CreateVersion7():N}.{extension}";
        var now = clock.UtcNow;
        var attached = seller.AttachLicenseDocument(access.Value.Member, request.LicenseId, key, contentType, now);
        if (attached.IsFailure)
        {
            return attached.Error;
        }

        await files.PutAsync(key, new MemoryStream(request.Bytes), contentType, cancellationToken);
        audit.Record(new AuditChange(seller.Id.Value, "license", request.LicenseId, "license.document_uploaded", After: new Dictionary<string, string?> { ["contentType"] = contentType }));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Map.License(attached.Value);
    }
}

/// <summary>Chave do documento para download: dono/gerente da loja do contexto, ou operador (rota admin com sellers.review).</summary>
public sealed record GetLicenseDocumentQuery(Guid? SellerId, Guid LicenseId) : IQuery<LicenseDocumentRef>;

public sealed record LicenseDocumentRef(string Key, string ContentType);

internal sealed class GetLicenseDocumentHandler(ISellerRepository sellers, ISellerContext context, ICurrentUser user) : IQueryHandler<GetLicenseDocumentQuery, LicenseDocumentRef>
{
    public async Task<Result<LicenseDocumentRef>> Handle(GetLicenseDocumentQuery request, CancellationToken cancellationToken)
    {
        Seller? seller;
        if (request.SellerId is { } adminSellerId)
        {
            seller = await sellers.GetAsync(new SellerId(adminSellerId), cancellationToken);
        }
        else
        {
            var access = await Store.LoadAsync(sellers, context, user, cancellationToken);
            if (access.IsFailure)
            {
                return access.Error;
            }

            if (!access.Value.Member.Role.CanEditStore())
            {
                return SellerErrors.RoleForbidden;
            }

            seller = access.Value.Seller;
        }

        var license = seller?.Licenses.SingleOrDefault(l => l.Id == request.LicenseId);
        return license?.DocumentKey is { } key ? new LicenseDocumentRef(key, license.DocumentContentType ?? "application/octet-stream") : SellerErrors.LicenseNotFound;
    }
}
