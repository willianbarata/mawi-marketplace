using Mawi.Market.SharedKernel.Domain;

namespace Mawi.Market.Modules.Sellers.Domain;

/// <summary>RN-SEL-03: dono, gerente, atendente, cozinha/expedição, financeiro; entregador (SPEC-DLV-001).</summary>
public enum SellerRole
{
    Owner = 0,
    Manager = 1,
    Attendant = 2,
    Kitchen = 3,
    Finance = 4,

    /// <summary>Entregador da própria loja (SPEC-DLV-001): só vê as entregas atribuídas a ele.</summary>
    Courier = 5,
}

public static class SellerRoles
{
    /// <summary>Dono e gerente editam a loja, licenças e a equipe.</summary>
    public static bool CanEditStore(this SellerRole role) => role is SellerRole.Owner or SellerRole.Manager;

    /// <summary>Só o dono mexe em quem é dono/gerente; o gerente cuida dos demais papéis.</summary>
    public static bool CanManage(this SellerRole actor, SellerRole target) => actor switch
    {
        SellerRole.Owner => true,
        SellerRole.Manager => target is not (SellerRole.Owner or SellerRole.Manager),
        _ => false,
    };
}

public sealed class Membership
{
    private Membership()
    {
    }

    internal Membership(SellerId sellerId, Guid accountId, SellerRole role, DateTimeOffset now)
    {
        SellerId = sellerId;
        AccountId = accountId;
        Role = role;
        JoinedAt = now;
    }

    public SellerId SellerId { get; private set; }

    public Guid AccountId { get; private set; }

    public SellerRole Role { get; private set; }

    public DateTimeOffset JoinedAt { get; private set; }

    internal void ChangeRole(SellerRole role) => Role = role;
}

public sealed class Invitation
{
    private Invitation()
    {
    }

    internal Invitation(SellerId sellerId, string phone, SellerRole role, Guid invitedBy, DateTimeOffset now, DateTimeOffset expiresAt)
    {
        Id = Ids.New();
        SellerId = sellerId;
        Phone = phone;
        Role = role;
        InvitedBy = invitedBy;
        CreatedAt = now;
        ExpiresAt = expiresAt;
    }

    public Guid Id { get; private set; }

    public SellerId SellerId { get; private set; }

    /// <summary>E.164 sem "+".</summary>
    public string Phone { get; private set; } = string.Empty;

    public SellerRole Role { get; private set; }

    public Guid InvitedBy { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? AcceptedAt { get; private set; }

    public Guid? AcceptedBy { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public bool IsOpen(DateTimeOffset now) => AcceptedAt is null && RevokedAt is null && ExpiresAt > now;

    internal void MarkAccepted(Guid accountId, DateTimeOffset now)
    {
        AcceptedAt = now;
        AcceptedBy = accountId;
    }

    internal void Revoke(DateTimeOffset now) => RevokedAt = now;
}

public enum LicenseStatus
{
    InReview = 0,
    Valid = 1,
    Expired = 2,
    Rejected = 3,
}

public sealed class License
{
    private License()
    {
    }

    internal License(SellerId sellerId, string type, string number, DateOnly validUntil, DateTimeOffset now)
    {
        Id = Ids.New();
        SellerId = sellerId;
        Type = type;
        Number = number;
        ValidUntil = validUntil;
        Status = LicenseStatus.InReview;
        SubmittedAt = now;
    }

    public Guid Id { get; private set; }

    public SellerId SellerId { get; private set; }

    public string Type { get; private set; } = string.Empty;

    public string Number { get; private set; } = string.Empty;

    public DateOnly ValidUntil { get; private set; }

    public LicenseStatus Status { get; private set; }

    public string? RejectionReason { get; private set; }

    public DateTimeOffset SubmittedAt { get; private set; }

    public DateTimeOffset? ExpiringNoticeSentAt { get; private set; }

    /// <summary>Documento da licença no S3 (privado: só dono/gerente e operador com sellers.review).</summary>
    public string? DocumentKey { get; private set; }

    public string? DocumentContentType { get; private set; }

    public DateTimeOffset? DocumentUploadedAt { get; private set; }

    /// <summary>Documento novo numa licença recusada volta para análise.</summary>
    internal void AttachDocument(string key, string contentType, DateTimeOffset now)
    {
        DocumentKey = key;
        DocumentContentType = contentType;
        DocumentUploadedAt = now;
        if (Status == LicenseStatus.Rejected)
        {
            Status = LicenseStatus.InReview;
            RejectionReason = null;
            SubmittedAt = now;
        }
    }

    internal void Review(bool approve, string? reason, DateOnly today)
    {
        Status = !approve ? LicenseStatus.Rejected : ValidUntil > today ? LicenseStatus.Valid : LicenseStatus.Expired;
        RejectionReason = approve ? null : reason?.Trim();
    }

    internal void Expire() => Status = LicenseStatus.Expired;

    internal void MarkExpiringNoticeSent(DateTimeOffset now) => ExpiringNoticeSentAt = now;
}

/// <summary>Toda decisão do operador fica registrada: quem, quando, motivo (§6.7).</summary>
public sealed class ReviewDecision
{
    private ReviewDecision()
    {
    }

    internal ReviewDecision(SellerId sellerId, string decision, Guid operatorId, string? reason, DateTimeOffset now)
    {
        Id = Ids.New();
        SellerId = sellerId;
        Decision = decision;
        OperatorId = operatorId;
        Reason = reason;
        DecidedAt = now;
    }

    public Guid Id { get; private set; }

    public SellerId SellerId { get; private set; }

    public string Decision { get; private set; } = string.Empty;

    public Guid OperatorId { get; private set; }

    public string? Reason { get; private set; }

    public DateTimeOffset DecidedAt { get; private set; }
}
