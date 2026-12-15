using Mawi.Market.Application.Abstractions;
using Mawi.Market.Modules.Sellers.Domain;
using Mawi.Market.SharedKernel.ValueObjects;

namespace Mawi.Market.Modules.Sellers.Application;

public sealed record AddressInput(string? ZipCode, string? Street, string? Number, string? Complement, string? District, string? City, string? State);

public sealed record AddressDto(string ZipCode, string Street, string Number, string? Complement, string District, string City, string State);

/// <summary>Loja de que a conta é membro (seletor de loja do portal).</summary>
public sealed record MySellerDto(Guid Id, string TradeName, string Status, string Role);

public sealed record SellerProfileDto(
    Guid Id,
    string Cnpj,
    string LegalName,
    string TradeName,
    string? Cnae,
    string Slug,
    string? PublicPhone,
    AddressDto? Address,
    bool HasPayout,
    string Status,
    string MyRole,
    string? ReviewNote,
    string? LogoUrl = null,
    string? LogoThumbUrl = null,
    string? CoverUrl = null,
    string? CoverThumbUrl = null);

public sealed record MemberDto(Guid AccountId, string? Name, string? MaskedPhone, string Role, DateTimeOffset JoinedAt);

public sealed record InvitationDto(Guid Id, string Phone, string Role, DateTimeOffset ExpiresAt);

public sealed record MyInvitationDto(Guid Id, Guid SellerId, string TradeName, string Role, DateTimeOffset ExpiresAt);

public sealed record LicenseDto(Guid Id, string Type, string Number, DateOnly ValidUntil, string Status, string? RejectionReason, bool HasDocument = false);

public sealed record DecisionDto(string Decision, string? Reason, Guid OperatorId, DateTimeOffset DecidedAt);

public sealed record SellerReviewItemDto(Guid Id, string TradeName, string LegalName, string Cnpj, string Status, string? City, DateTimeOffset? SubmittedAt, string? LogoThumbUrl = null);

public sealed record SellerReviewDetailDto(
    SellerReviewItemDto Seller,
    string? Cnae,
    string? PublicPhone,
    AddressDto? Address,
    int MemberCount,
    IReadOnlyList<LicenseDto> Licenses,
    IReadOnlyList<DecisionDto> Decisions,
    string? LogoUrl = null,
    string? LogoThumbUrl = null,
    string? CoverUrl = null,
    string? CoverThumbUrl = null);

public sealed record PublicSellerDto(
    string Slug,
    string TradeName,
    string LegalName,
    string Cnpj,
    string? PublicPhone,
    string? District,
    string? City,
    string? State,
    StoreStatusDto Status,
    OpeningHoursDto? Hours,
    string? LogoUrl = null,
    string? LogoThumbUrl = null,
    string? CoverUrl = null,
    string? CoverThumbUrl = null);

public sealed record PublicSellerCardDto(
    string Slug,
    string TradeName,
    string? District,
    string? City,
    string? State,
    StoreStatusDto Status,
    string? LogoUrl = null,
    string? LogoThumbUrl = null,
    string? CoverUrl = null,
    string? CoverThumbUrl = null);

internal static class Map
{
    public static string Status(SellerStatus status) => status switch
    {
        SellerStatus.Draft => "draft",
        SellerStatus.InReview => "in_review",
        SellerStatus.Approved => "approved",
        SellerStatus.ChangesRequested => "changes_requested",
        SellerStatus.Rejected => "rejected",
        SellerStatus.Suspended => "suspended",
        _ => status.ToString(),
    };

    public static SellerStatus? ParseStatus(string? value) =>
        Enum.GetValues<SellerStatus>().Where(s => Status(s) == value).Cast<SellerStatus?>().FirstOrDefault();

    public static string Role(SellerRole role) => role.ToString().ToLowerInvariant();

    public static SellerRole? ParseRole(string? value) =>
        Enum.TryParse<SellerRole>(value, ignoreCase: true, out var role) && Enum.IsDefined(role) && !int.TryParse(value, out _) ? role : null;

    public static string License(LicenseStatus status) => status switch
    {
        LicenseStatus.InReview => "in_review",
        LicenseStatus.Valid => "valid",
        LicenseStatus.Expired => "expired",
        LicenseStatus.Rejected => "rejected",
        _ => status.ToString(),
    };

    public static string FormatPhone(string e164) =>
        Phone.Create(e164) is { IsSuccess: true } p ? p.Value.Formatted : e164;

    public static AddressDto? Address(Address? a) =>
        a is null ? null : new AddressDto(a.ZipCode, a.Street, a.Number, a.Complement, a.District, a.City, a.State);

    public static LicenseDto License(License l) => new(l.Id, l.Type, l.Number, l.ValidUntil, License(l.Status), l.RejectionReason, l.DocumentKey is not null);

    public static string? ReviewNote(Seller s) =>
        s.Status is SellerStatus.ChangesRequested or SellerStatus.Rejected or SellerStatus.Suspended
            ? s.Decisions.OrderByDescending(d => d.DecidedAt).FirstOrDefault()?.Reason
            : null;

    public static string FormatCnpj(string cnpj) => Cnpj.Create(cnpj) is { IsSuccess: true } c ? c.Value.Formatted : cnpj;

    public static string? PublicFileUrl(string? key) => key is null ? null : FileUrls.Public(key);

    public static SellerProfileDto Profile(Seller s, Membership me) => new(
        s.Id.Value,
        FormatCnpj(s.Cnpj),
        s.LegalName,
        s.TradeName,
        s.Cnae,
        s.Slug,
        s.PublicPhone is null ? null : FormatPhone(s.PublicPhone),
        Address(s.Address),
        s.PayoutPixKey is not null,
        Status(s.Status),
        Role(me.Role),
        ReviewNote(s),
        PublicFileUrl(s.LogoKey),
        PublicFileUrl(s.LogoThumbKey),
        PublicFileUrl(s.CoverKey),
        PublicFileUrl(s.CoverThumbKey));

    public static SellerReviewItemDto ReviewItem(Seller s) =>
        new(s.Id.Value, s.TradeName, s.LegalName, FormatCnpj(s.Cnpj), Status(s.Status), s.Address?.City, s.SubmittedAt, PublicFileUrl(s.LogoThumbKey));
}
