using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.ValueObjects;

namespace Mawi.Market.Modules.Sellers.Domain;

public readonly record struct SellerId(Guid Value)
{
    public static SellerId New() => new(Ids.New());

    public override string ToString() => Value.ToString();
}

/// <summary>RN-SEL-04: Rascunho → Em análise → Aprovada | Pendente de ajuste | Recusada; Aprovada → Suspensa.</summary>
public enum SellerStatus
{
    Draft = 0,
    InReview = 1,
    Approved = 2,
    ChangesRequested = 3,
    Rejected = 4,
    Suspended = 5,
}

/// <summary>Slot de identidade visual da loja (SPEC-SEL-003).</summary>
public enum StoreImageSlot
{
    Logo = 0,
    Cover = 1,
}

/// <summary>Dados da empresa na base pública (RN-SEL-05).</summary>
public sealed record CompanyRecord(string LegalName, string? TradeName, string? Cnae, bool IsActive);

public sealed record SellerSubmitted(SellerId SellerId, string TradeName) : DomainEvent;

public sealed record SellerApproved(SellerId SellerId) : DomainEvent;

public sealed record SellerSuspended(SellerId SellerId, string Reason) : DomainEvent;

public sealed record MemberInvited(SellerId SellerId, Guid InvitationId, string Phone, SellerRole Role) : DomainEvent;

public sealed record LicenseExpiring(SellerId SellerId, string LicenseType, DateOnly ValidUntil, IReadOnlyList<Guid> NotifyAccountIds) : DomainEvent;

public sealed record LicenseExpired(SellerId SellerId, string LicenseType, IReadOnlyList<Guid> NotifyAccountIds) : DomainEvent;

/// <summary>
/// Loja (pessoa jurídica) que vende no MAWI (docs/20 §20.2). Uma conta pode ser membro de várias lojas (RN-SEL-06);
/// só aparece para consumidores depois da revisão humana (RN-SEL-04).
/// </summary>
public sealed class Seller : AggregateRoot<SellerId>
{
    public const int NameMaxLength = 120;
    public const int ReasonMaxLength = 500;
    public static readonly TimeSpan InvitationLifetime = TimeSpan.FromDays(7);
    public const int ExpiringNoticeDays = 30;

    /// <summary>Mesmos valores de <c>Contracts.LicenseTypes</c> (o domínio não referencia o contrato).</summary>
    public static readonly IReadOnlySet<string> KnownLicenseTypes =
        new HashSet<string>(["anp_glp_reseller", "operating_permit", "sanitary_license", "afe", "crf"]);

    private readonly List<Membership> _members = [];
    private readonly List<Invitation> _invitations = [];
    private readonly List<License> _licenses = [];
    private readonly List<ReviewDecision> _decisions = [];

    private Seller()
    {
    }

    private Seller(SellerId id, Cnpj cnpj, CompanyRecord company, DateTimeOffset now)
        : base(id)
    {
        Cnpj = cnpj.Value;
        LegalName = company.LegalName.Trim();
        TradeName = string.IsNullOrWhiteSpace(company.TradeName) ? LegalName : company.TradeName.Trim();
        Cnae = company.Cnae;
        Slug = Domain.SlugFor(TradeName, id);
        Status = SellerStatus.Draft;
        CreatedAt = now;
    }

    /// <summary>14 posições, sem máscara. Única entre lojas.</summary>
    public string Cnpj { get; private set; } = string.Empty;

    public string LegalName { get; private set; } = string.Empty;

    public string TradeName { get; private set; } = string.Empty;

    public string? Cnae { get; private set; }

    public string Slug { get; private set; } = string.Empty;

    /// <summary>Telefone público da loja (E.164 sem "+").</summary>
    public string? PublicPhone { get; private set; }

    public Address? Address { get; private set; }

    /// <summary>Dados de recebimento provisórios (chave Pix) até o PSP do ADR-005. Só o dono altera (RN-SEL-03).</summary>
    public string? PayoutPixKey { get; private set; }

    /// <summary>Chaves públicas de logo e capa da loja no armazenamento (SPEC-SEL-003).</summary>
    public string? LogoKey { get; private set; }

    public string? LogoThumbKey { get; private set; }

    public string? CoverKey { get; private set; }

    public string? CoverThumbKey { get; private set; }

    public SellerStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? SubmittedAt { get; private set; }

    public IReadOnlyList<Membership> Members => _members;

    public IReadOnlyList<Invitation> Invitations => _invitations;

    public IReadOnlyList<License> Licenses => _licenses;

    public IReadOnlyList<ReviewDecision> Decisions => _decisions;

    public bool IsApproved => Status == SellerStatus.Approved;

    /// <summary>Horário semanal (SPEC-SEL-002). Nulo = sem horário cadastrado (aberta enquanto visível).</summary>
    public OpeningHours? OpeningHours { get; private set; }

    /// <summary>"Fechar agora": vale até alguém reabrir (RN-SEL2-03).</summary>
    public DateTimeOffset? ManuallyClosedAt { get; private set; }

    public Guid? ManuallyClosedBy { get; private set; }

    public DateTimeOffset? PausedUntil { get; private set; }

    public Guid? PausedBy { get; private set; }

    public static readonly IReadOnlySet<int> PauseMinutes = new HashSet<int>([15, 30, 60]);

    public StoreStatus StatusAt(DateTimeOffset utcNow, TimeZoneInfo zone) =>
        StoreClock.StatusAt(OpeningHours, ManuallyClosedAt, PausedUntil, utcNow, zone);

    /// <summary>Horário: só dono/gerente (RN-SEL2-05, CA-SEL2-05).</summary>
    public Result SetOpeningHours(Membership actor, OpeningHours? hours)
    {
        if (!actor.Role.CanEditStore())
        {
            return SellerErrors.RoleForbidden;
        }

        OpeningHours = hours;
        return Result.Success();
    }

    /// <summary>Pausa rápida por qualquer membro; nova pausa substitui a anterior (RN-SEL2-04). Sem membro = pausa automática.</summary>
    public Result Pause(Guid? byAccountId, int minutes, DateTimeOffset now)
    {
        if (!PauseMinutes.Contains(minutes))
        {
            return SellerErrors.InvalidPause;
        }

        PausedUntil = now.AddMinutes(minutes);
        PausedBy = byAccountId;
        return Result.Success();
    }

    public void Resume()
    {
        PausedUntil = null;
        PausedBy = null;
    }

    public void CloseNow(Guid byAccountId, DateTimeOffset now)
    {
        ManuallyClosedAt ??= now;
        ManuallyClosedBy ??= byAccountId;
    }

    public void Reopen()
    {
        ManuallyClosedAt = null;
        ManuallyClosedBy = null;
        PausedUntil = null;
        PausedBy = null;
    }

    /// <summary>Cria a loja em rascunho com a conta como dona (RN-SEL-05: CNPJ ativo).</summary>
    public static Result<Seller> Create(Cnpj cnpj, CompanyRecord company, Guid ownerAccountId, DateTimeOffset now, SellerId? id = null)
    {
        if (!company.IsActive)
        {
            return SellerErrors.CnpjInactive;
        }

        var seller = new Seller(id ?? SellerId.New(), cnpj, company, now);
        seller._members.Add(new Membership(seller.Id, ownerAccountId, SellerRole.Owner, now));
        return seller;
    }

    public Membership? MemberOf(Guid accountId) => _members.SingleOrDefault(m => m.AccountId == accountId);

    public Result UpdateProfile(Membership actor, string? tradeName, Phone? publicPhone, Address? address)
    {
        if (!actor.Role.CanEditStore())
        {
            return SellerErrors.RoleForbidden;
        }

        if (Status is SellerStatus.InReview or SellerStatus.Rejected)
        {
            return SellerErrors.NotEditable;
        }

        if (tradeName is not null)
        {
            var name = tradeName.Trim();
            if (name.Length is 0 or > NameMaxLength)
            {
                return SellerErrors.InvalidName;
            }

            TradeName = name;
        }

        if (publicPhone is not null)
        {
            PublicPhone = publicPhone.Value;
        }

        if (address is not null)
        {
            Address = address;
        }

        return Result.Success();
    }

    /// <summary>Verifica permissão e situação editável para logo e capa (SPEC-SEL-003 RN-SEL3-01/02).</summary>
    public Result CanEditBranding(Membership actor)
    {
        if (!actor.Role.CanEditStore())
        {
            return SellerErrors.RoleForbidden;
        }

        if (Status is SellerStatus.InReview or SellerStatus.Rejected)
        {
            return SellerErrors.NotEditable;
        }

        return Result.Success();
    }

    /// <summary>Define logo ou capa da loja, devolvendo as chaves antigas para limpeza (RN-SEL3-04).</summary>
    public Result<(string? OldKey, string? OldThumbKey)> SetImage(Membership actor, StoreImageSlot slot, string key, string thumbKey)
    {
        var check = CanEditBranding(actor);
        if (check.IsFailure)
        {
            return check.Error;
        }

        if (slot == StoreImageSlot.Logo)
        {
            var old = (LogoKey, LogoThumbKey);
            LogoKey = key;
            LogoThumbKey = thumbKey;
            return old;
        }
        else
        {
            var old = (CoverKey, CoverThumbKey);
            CoverKey = key;
            CoverThumbKey = thumbKey;
            return old;
        }
    }

    /// <summary>Remove logo ou capa da loja, devolvendo as chaves antigas para limpeza (RN-SEL3-04).</summary>
    public Result<(string? OldKey, string? OldThumbKey)> RemoveImage(Membership actor, StoreImageSlot slot)
    {
        var check = CanEditBranding(actor);
        if (check.IsFailure)
        {
            return check.Error;
        }

        if (slot == StoreImageSlot.Logo)
        {
            var old = (LogoKey, LogoThumbKey);
            LogoKey = null;
            LogoThumbKey = null;
            return old;
        }
        else
        {
            var old = (CoverKey, CoverThumbKey);
            CoverKey = null;
            CoverThumbKey = null;
            return old;
        }
    }

    /// <summary>Dados de recebimento: só o dono (RN-SEL-03, CA-SEL-05).</summary>
    public Result SetPayout(Membership actor, string pixKey)
    {
        if (actor.Role != SellerRole.Owner)
        {
            return SellerErrors.RoleForbidden;
        }

        var key = pixKey.Trim();
        if (key.Length is 0 or > 77)
        {
            return SellerErrors.InvalidPixKey;
        }

        PayoutPixKey = key;
        return Result.Success();
    }

    /// <summary>Envia para revisão humana (RN-SEL-04). Precisa de endereço e telefone.</summary>
    public Result Submit(Membership actor, DateTimeOffset now)
    {
        if (actor.Role != SellerRole.Owner)
        {
            return SellerErrors.RoleForbidden;
        }

        if (Status is not (SellerStatus.Draft or SellerStatus.ChangesRequested))
        {
            return SellerErrors.InvalidTransition;
        }

        if (Address is null || PublicPhone is null)
        {
            return SellerErrors.Incomplete;
        }

        Status = SellerStatus.InReview;
        SubmittedAt = now;
        Raise(new SellerSubmitted(Id, TradeName));
        return Result.Success();
    }

    public Result Approve(Guid operatorId, DateTimeOffset now) =>
        Decide(SellerStatus.InReview, SellerStatus.Approved, "approved", operatorId, null, now, () => Raise(new SellerApproved(Id)));

    public Result RequestChanges(Guid operatorId, string reason, DateTimeOffset now) =>
        Decide(SellerStatus.InReview, SellerStatus.ChangesRequested, "changes_requested", operatorId, reason, now);

    public Result Reject(Guid operatorId, string reason, DateTimeOffset now) =>
        Decide(SellerStatus.InReview, SellerStatus.Rejected, "rejected", operatorId, reason, now);

    public Result Suspend(Guid operatorId, string reason, DateTimeOffset now) =>
        Decide(SellerStatus.Approved, SellerStatus.Suspended, "suspended", operatorId, reason, now, () => Raise(new SellerSuspended(Id, reason.Trim())));

    /// <summary>Convida pelo telefone; expira em 7 dias. Gerente não convida dono nem gerente (RN-SEL-03).</summary>
    public Result<Invitation> Invite(Membership actor, Phone phone, SellerRole role, DateTimeOffset now)
    {
        if (!actor.Role.CanManage(role))
        {
            return SellerErrors.RoleForbidden;
        }

        if (role == SellerRole.Owner)
        {
            return SellerErrors.OnlyOneOwner;
        }

        if (_invitations.Any(i => i.Phone == phone.Value && i.IsOpen(now)))
        {
            return SellerErrors.AlreadyInvited;
        }

        var invitation = new Invitation(Id, phone.Value, role, actor.AccountId, now, now.Add(InvitationLifetime));
        _invitations.Add(invitation);
        Raise(new MemberInvited(Id, invitation.Id, invitation.Phone, role));
        return invitation;
    }

    public Result RevokeInvitation(Membership actor, Guid invitationId, DateTimeOffset now)
    {
        var invitation = _invitations.SingleOrDefault(i => i.Id == invitationId && i.IsOpen(now));
        if (invitation is null)
        {
            return SellerErrors.InvitationNotFound;
        }

        if (!actor.Role.CanManage(invitation.Role))
        {
            return SellerErrors.RoleForbidden;
        }

        invitation.Revoke(now);
        return Result.Success();
    }

    /// <summary>A pessoa entra com o telefone convidado e aceita: vira membro com o papel do convite (CA-SEL-06).</summary>
    public Result Accept(Guid invitationId, Guid accountId, string accountPhone, DateTimeOffset now)
    {
        var invitation = _invitations.SingleOrDefault(i => i.Id == invitationId);
        if (invitation is null || invitation.Phone != accountPhone || !invitation.IsOpen(now))
        {
            return SellerErrors.InvitationNotFound;
        }

        invitation.MarkAccepted(accountId, now);
        if (MemberOf(accountId) is null)
        {
            _members.Add(new Membership(Id, accountId, invitation.Role, now));
        }

        return Result.Success();
    }

    public Result ChangeRole(Membership actor, Guid accountId, SellerRole role)
    {
        var member = MemberOf(accountId);
        if (member is null)
        {
            return SellerErrors.MemberNotFound;
        }

        if (member.Role == SellerRole.Owner || role == SellerRole.Owner)
        {
            return SellerErrors.OnlyOneOwner;
        }

        if (!actor.Role.CanManage(member.Role) || !actor.Role.CanManage(role))
        {
            return SellerErrors.RoleForbidden;
        }

        member.ChangeRole(role);
        return Result.Success();
    }

    public Result RemoveMember(Membership actor, Guid accountId)
    {
        var member = MemberOf(accountId);
        if (member is null)
        {
            return SellerErrors.MemberNotFound;
        }

        if (member.Role == SellerRole.Owner)
        {
            return SellerErrors.OnlyOneOwner;
        }

        if (!actor.Role.CanManage(member.Role))
        {
            return SellerErrors.RoleForbidden;
        }

        _members.Remove(member);
        return Result.Success();
    }

    /// <summary>Envia uma licença para o operador revisar (RN-SEL-01).</summary>
    public Result<License> AddLicense(Membership actor, string type, string number, DateOnly validUntil, DateOnly today, DateTimeOffset now)
    {
        if (!actor.Role.CanEditStore())
        {
            return SellerErrors.RoleForbidden;
        }

        if (!KnownLicenseTypes.Contains(type))
        {
            return SellerErrors.InvalidLicenseType;
        }

        var trimmed = number.Trim();
        if (trimmed.Length is 0 or > 60)
        {
            return SellerErrors.InvalidLicenseNumber;
        }

        if (validUntil <= today)
        {
            return SellerErrors.LicenseAlreadyExpired;
        }

        var license = new License(Id, type, trimmed, validUntil, now);
        _licenses.Add(license);
        return license;
    }

    public Result<License> AttachLicenseDocument(Membership actor, Guid licenseId, string key, string contentType, DateTimeOffset now)
    {
        if (!actor.Role.CanEditStore())
        {
            return SellerErrors.RoleForbidden;
        }

        var license = _licenses.SingleOrDefault(l => l.Id == licenseId);
        if (license is null)
        {
            return SellerErrors.LicenseNotFound;
        }

        license.AttachDocument(key, contentType, now);
        return license;
    }

    public Result ReviewLicense(Guid licenseId, bool approve, Guid operatorId, string? reason, DateOnly today, DateTimeOffset now)
    {
        var license = _licenses.SingleOrDefault(l => l.Id == licenseId);
        if (license is null)
        {
            return SellerErrors.LicenseNotFound;
        }

        if (license.Status != LicenseStatus.InReview)
        {
            return SellerErrors.InvalidTransition;
        }

        if (!approve && string.IsNullOrWhiteSpace(reason))
        {
            return SellerErrors.ReasonRequired;
        }

        license.Review(approve, reason, today);
        _decisions.Add(new ReviewDecision(Id, approve ? "license_approved" : "license_rejected", operatorId, $"{license.Type} {license.Number}" + (reason is null ? string.Empty : $": {reason.Trim()}"), now));
        return Result.Success();
    }

    /// <summary>
    /// Rotina diária (RN-SEL-01): licença vencida suspende a categoria (CA-SEL-02); a 30 dias do vencimento, avisa dono e
    /// gerentes uma vez só (CA-SEL-08).
    /// </summary>
    public void CheckLicenses(DateOnly today, DateTimeOffset now)
    {
        var notify = _members.Where(m => m.Role.CanEditStore()).Select(m => m.AccountId).ToArray();
        foreach (var license in _licenses.Where(l => l.Status == LicenseStatus.Valid))
        {
            if (license.ValidUntil <= today)
            {
                license.Expire();
                Raise(new LicenseExpired(Id, license.Type, notify));
            }
            else if (license.ValidUntil <= today.AddDays(ExpiringNoticeDays) && license.ExpiringNoticeSentAt is null)
            {
                license.MarkExpiringNoticeSent(now);
                Raise(new LicenseExpiring(Id, license.Type, license.ValidUntil, notify));
            }
        }
    }

    public bool HasValidLicense(string type, DateOnly today) =>
        _licenses.Any(l => l.Type == type && l.Status == LicenseStatus.Valid && l.ValidUntil > today);

    private Result Decide(SellerStatus from, SellerStatus to, string decision, Guid operatorId, string? reason, DateTimeOffset now, Action? after = null)
    {
        if (Status != from)
        {
            return SellerErrors.InvalidTransition;
        }

        if (to != SellerStatus.Approved && string.IsNullOrWhiteSpace(reason))
        {
            return SellerErrors.ReasonRequired;
        }

        if (reason is { Length: > ReasonMaxLength })
        {
            return SellerErrors.ReasonTooLong;
        }

        Status = to;
        _decisions.Add(new ReviewDecision(Id, decision, operatorId, reason?.Trim(), now));
        after?.Invoke();
        return Result.Success();
    }
}

internal static class Domain
{
    /// <summary>Slug do nome + 6 caracteres do id, para não colidir entre lojas com o mesmo nome.</summary>
    public static string SlugFor(string name, SellerId id) => $"{SharedKernel.ValueObjects.Slug.From(name).Value}-{id.Value.ToString("N")[^6..]}";
}
