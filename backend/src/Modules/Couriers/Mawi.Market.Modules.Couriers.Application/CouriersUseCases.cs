using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Audit.Contracts;
using Mawi.Market.Modules.Couriers.Contracts;
using Mawi.Market.Modules.Couriers.Domain;
using Mawi.Market.Modules.Geo.Contracts;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;
using Microsoft.Extensions.Logging;

namespace Mawi.Market.Modules.Couriers.Application;

public sealed class CouriersOptions
{
    public const string Section = "Couriers";

    public int DefaultBackgroundCheckValidityDays { get; set; } = 180;
}

public interface ICouriersStore
{
    Task<CourierProfile?> GetByAccountAsync(Guid accountId, CancellationToken cancellationToken);

    Task<CourierProfile?> GetByIdAsync(Guid profileId, CancellationToken cancellationToken);

    Task<bool> CpfExistsForOtherAsync(string cpf, Guid excludeAccountId, CancellationToken cancellationToken);

    Task<IReadOnlyList<CourierProfile>> ListAsync(CourierStatus? status, string? city, CancellationToken cancellationToken);

    Task<IReadOnlyList<CourierProfile>> ListApprovedOnlineAsync(string city, string state, IReadOnlyCollection<CourierVehicleType>? vehicles, CancellationToken cancellationToken);

    Task<IReadOnlyList<CourierProfile>> ListApprovedWithDocumentsAsync(CancellationToken cancellationToken);

    Task<CourierAvailabilitySession?> GetOpenSessionAsync(Guid profileId, CancellationToken cancellationToken);

    Task<IReadOnlyList<CourierAvailabilitySession>> ListSessionsSinceAsync(Guid profileId, DateTimeOffset since, CancellationToken cancellationToken);

    void AddProfile(CourierProfile profile);

    void AddSession(CourierAvailabilitySession session);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

// ---------- DTOs ----------

public sealed record CourierDocumentDto(
    Guid Id,
    string Kind,
    string ContentType,
    DateTimeOffset? ExpiresAt,
    string Status,
    DateTimeOffset UploadedAt);

public sealed record CourierProfileDto(
    Guid Id,
    Guid AccountId,
    string FullName,
    string CpfMasked,
    string PixKeyMasked,
    string City,
    string State,
    string VehicleType,
    string? VehiclePlate,
    string? VehicleModel,
    string Status,
    string? RejectionReason,
    bool IsOnline,
    double? LastLatitude,
    double? LastLongitude,
    double RatingAverage,
    double AcceptanceRate,
    int CompletedDeliveriesCount,
    IReadOnlyList<string> RequiredDocuments,
    IReadOnlyList<CourierDocumentDto> Documents,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record CourierIndicatorsDto(
    int CompletedDeliveries,
    int OffersReceived,
    int OffersAccepted,
    double AcceptanceRate,
    int CancelledAfterAccept,
    double RatingAverage,
    double OnlineHours30d,
    double DeliveryHoursTotal);

public sealed record CourierExpirationsResultDto(int SuspendedCount);

public sealed record UpsertCourierProfileInput(
    string FullName,
    string Cpf,
    string PixKey,
    string City,
    string State,
    string VehicleType,
    string? VehiclePlate,
    string? VehicleModel);

public static class CourierMap
{
    public static string VehicleName(CourierVehicleType v) => v switch
    {
        CourierVehicleType.Foot => "foot",
        CourierVehicleType.Bike => "bike",
        CourierVehicleType.Motorcycle => "motorcycle",
        CourierVehicleType.Car => "car",
        _ => "bike",
    };

    public static CourierVehicleType? ParseVehicle(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "foot" => CourierVehicleType.Foot,
        "bike" => CourierVehicleType.Bike,
        "motorcycle" => CourierVehicleType.Motorcycle,
        "car" => CourierVehicleType.Car,
        _ => null,
    };

    public static string StatusName(CourierStatus s) => s switch
    {
        CourierStatus.Draft => "draft",
        CourierStatus.PendingReview => "pending_review",
        CourierStatus.Approved => "approved",
        CourierStatus.Rejected => "rejected",
        CourierStatus.SuspendedDocumentExpired => "suspended_document_expired",
        CourierStatus.SuspendedManual => "suspended_manual",
        _ => "draft",
    };

    public static CourierStatus? ParseStatus(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "draft" => CourierStatus.Draft,
        "pending_review" => CourierStatus.PendingReview,
        "approved" => CourierStatus.Approved,
        "rejected" => CourierStatus.Rejected,
        "suspended_document_expired" => CourierStatus.SuspendedDocumentExpired,
        "suspended_manual" => CourierStatus.SuspendedManual,
        _ => null,
    };

    public static string DocKindName(CourierDocKind k) => k switch
    {
        CourierDocKind.Selfie => "selfie",
        CourierDocKind.Cnh => "cnh",
        CourierDocKind.VehicleDoc => "vehicle_doc",
        CourierDocKind.Declaration => "declaration",
        CourierDocKind.BackgroundCheck => "background_check",
        _ => "selfie",
    };

    public static CourierDocKind? ParseDocKind(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "selfie" => CourierDocKind.Selfie,
        "cnh" => CourierDocKind.Cnh,
        "vehicle_doc" => CourierDocKind.VehicleDoc,
        "declaration" => CourierDocKind.Declaration,
        "background_check" => CourierDocKind.BackgroundCheck,
        _ => null,
    };

    public static string DocStatusName(CourierDocStatus s) => s switch
    {
        CourierDocStatus.Pending => "pending",
        CourierDocStatus.Approved => "approved",
        CourierDocStatus.Rejected => "rejected",
        CourierDocStatus.Expired => "expired",
        _ => "pending",
    };

    public static string MaskCpf(string cpf) =>
        cpf.Length == 11 ? $"***.{cpf[3..6]}.{cpf[6..9]}-**" : "***";

    public static CourierProfileDto Profile(CourierProfile p) => new(
        p.Id,
        p.AccountId,
        p.FullName,
        MaskCpf(p.Cpf),
        MaskCpf(p.PixKey),
        p.City,
        p.State,
        VehicleName(p.VehicleType),
        p.VehiclePlate,
        p.VehicleModel,
        StatusName(p.Status),
        p.RejectionReason,
        p.IsOnline,
        p.LastLatitude,
        p.LastLongitude,
        p.RatingAverage,
        p.AcceptanceRate(),
        p.CompletedDeliveriesCount,
        p.RequiredDocumentKinds().Select(DocKindName).ToList(),
        p.Documents.OrderByDescending(d => d.UploadedAt).Select(d => new CourierDocumentDto(
            d.Id,
            DocKindName(d.Kind),
            d.ContentType,
            d.ExpiresAt,
            DocStatusName(d.Status),
            d.UploadedAt)).ToList(),
        p.CreatedAt,
        p.UpdatedAt);
}

// ---------- Entregador (/api/v1/courier/*) ----------

public sealed record GetMyCourierProfileQuery : IQuery<CourierProfileDto>;

internal sealed class GetMyCourierProfileHandler(ICouriersStore store, ICurrentUser user)
    : IQueryHandler<GetMyCourierProfileQuery, CourierProfileDto>
{
    public async Task<Result<CourierProfileDto>> Handle(GetMyCourierProfileQuery request, CancellationToken cancellationToken)
    {
        var profile = await store.GetByAccountAsync(user.UserId!.Value, cancellationToken);
        return profile is null ? CouriersErrors.ProfileNotFound : CourierMap.Profile(profile);
    }
}

public sealed record UpsertMyCourierProfileCommand(UpsertCourierProfileInput Input) : ICommand<CourierProfileDto>;

internal sealed class UpsertMyCourierProfileHandler(
    ICouriersStore store,
    ICityDirectory cities,
    ICurrentUser user,
    IClock clock) : ICommandHandler<UpsertMyCourierProfileCommand, CourierProfileDto>
{
    public async Task<Result<CourierProfileDto>> Handle(UpsertMyCourierProfileCommand request, CancellationToken cancellationToken)
    {
        var vehicle = CourierMap.ParseVehicle(request.Input.VehicleType);
        if (vehicle is null)
        {
            return CouriersErrors.InvalidVehicle;
        }

        var city = await cities.FindByNameAsync(request.Input.City?.Trim() ?? string.Empty, request.Input.State?.Trim().ToUpperInvariant() ?? string.Empty, cancellationToken);
        if (city is null)
        {
            return CouriersErrors.CityNotServed;
        }

        var accountId = user.UserId!.Value;
        var cleanCpf = CpfValidator.DigitsOnly(request.Input.Cpf);
        if (CpfValidator.IsValid(cleanCpf) && await store.CpfExistsForOtherAsync(cleanCpf, accountId, cancellationToken))
        {
            return CouriersErrors.CpfAlreadyRegistered;
        }

        var now = clock.UtcNow;
        var existing = await store.GetByAccountAsync(accountId, cancellationToken);
        if (existing is null)
        {
            var created = CourierProfile.Create(
                accountId,
                request.Input.FullName,
                request.Input.Cpf,
                request.Input.PixKey,
                city.Name,
                city.State,
                vehicle.Value,
                request.Input.VehiclePlate,
                request.Input.VehicleModel,
                now);
            if (created.IsFailure)
            {
                return created.Error;
            }

            store.AddProfile(created.Value);
            await store.SaveChangesAsync(cancellationToken);
            return CourierMap.Profile(created.Value);
        }

        var updated = existing.UpdateDetails(
            request.Input.FullName,
            request.Input.Cpf,
            request.Input.PixKey,
            city.Name,
            city.State,
            vehicle.Value,
            request.Input.VehiclePlate,
            request.Input.VehicleModel,
            now);
        if (updated.IsFailure)
        {
            return updated.Error;
        }

        await store.SaveChangesAsync(cancellationToken);
        return CourierMap.Profile(existing);
    }
}

public sealed record UploadCourierDocumentCommand(string Kind, byte[] Bytes, string ContentType, DateTimeOffset? ExpiresAt)
    : ICommand<CourierProfileDto>;

internal sealed class UploadCourierDocumentHandler(
    ICouriersStore store,
    IFileStorage files,
    CouriersOptions options,
    ICurrentUser user,
    IClock clock) : ICommandHandler<UploadCourierDocumentCommand, CourierProfileDto>
{
    public async Task<Result<CourierProfileDto>> Handle(UploadCourierDocumentCommand request, CancellationToken cancellationToken)
    {
        var kind = CourierMap.ParseDocKind(request.Kind);
        if (kind is null)
        {
            return CouriersErrors.InvalidDocKind;
        }

        var profile = await store.GetByAccountAsync(user.UserId!.Value, cancellationToken);
        if (profile is null)
        {
            return CouriersErrors.ProfileNotFound;
        }

        var now = clock.UtcNow;
        var expiresAt = request.ExpiresAt;
        if (CourierProfile.RequiresExpiry(kind.Value) && (!expiresAt.HasValue || expiresAt.Value <= now))
        {
            return CouriersErrors.ExpiryRequired;
        }

        if (kind.Value == CourierDocKind.BackgroundCheck && !expiresAt.HasValue)
        {
            expiresAt = now.AddDays(options.DefaultBackgroundCheckValidityDays);
        }

        var ext = request.ContentType.Contains("pdf", StringComparison.OrdinalIgnoreCase) ? "pdf" : "jpg";
        var key = $"private/couriers/{profile.Id:N}/{CourierMap.DocKindName(kind.Value)}_{Guid.CreateVersion7():N}.{ext}";
        await files.PutAsync(key, new MemoryStream(request.Bytes), request.ContentType, cancellationToken);

        profile.AttachDocument(kind.Value, key, request.ContentType, expiresAt, now);
        await store.SaveChangesAsync(cancellationToken);
        return CourierMap.Profile(profile);
    }
}

public sealed record SubmitCourierProfileCommand : ICommand<CourierProfileDto>;

internal sealed class SubmitCourierProfileHandler(ICouriersStore store, ICurrentUser user, IClock clock)
    : ICommandHandler<SubmitCourierProfileCommand, CourierProfileDto>
{
    public async Task<Result<CourierProfileDto>> Handle(SubmitCourierProfileCommand request, CancellationToken cancellationToken)
    {
        var profile = await store.GetByAccountAsync(user.UserId!.Value, cancellationToken);
        if (profile is null)
        {
            return CouriersErrors.ProfileNotFound;
        }

        var res = profile.Submit(clock.UtcNow);
        if (res.IsFailure)
        {
            return res.Error;
        }

        await store.SaveChangesAsync(cancellationToken);
        return CourierMap.Profile(profile);
    }
}

public sealed record SetCourierAvailabilityCommand(bool IsOnline, double? Latitude, double? Longitude)
    : ICommand<CourierProfileDto>;

internal sealed class SetCourierAvailabilityHandler(
    ICouriersStore store,
    ICurrentUser user,
    IAuditTrail audit,
    IEventBus bus,
    IClock clock) : ICommandHandler<SetCourierAvailabilityCommand, CourierProfileDto>
{
    public async Task<Result<CourierProfileDto>> Handle(SetCourierAvailabilityCommand request, CancellationToken cancellationToken)
    {
        var profile = await store.GetByAccountAsync(user.UserId!.Value, cancellationToken);
        if (profile is null)
        {
            return CouriersErrors.ProfileNotFound;
        }

        var now = clock.UtcNow;
        var wasApproved = profile.Status == CourierStatus.Approved;
        var res = profile.SetOnline(request.IsOnline, request.Latitude, request.Longitude, now);
        if (res.IsFailure)
        {
            // Se suspendeu agora por documento vencido, persiste e audita (RN-LOG-07)
            if (wasApproved && profile.Status == CourierStatus.SuspendedDocumentExpired)
            {
                var open = await store.GetOpenSessionAsync(profile.Id, cancellationToken);
                open?.Close(now);
                audit.Record(new AuditChange(null, "courier_profile", profile.Id, "couriers.suspended_document_expired", After: new Dictionary<string, string?> { ["reason"] = profile.RejectionReason }));
                bus.Publish(new CourierSuspendedIntegrationEvent(profile.Id, profile.AccountId, profile.RejectionReason ?? "Documento vencido"));
                await store.SaveChangesAsync(cancellationToken);
            }

            return res.Error;
        }

        var openSession = await store.GetOpenSessionAsync(profile.Id, cancellationToken);
        if (request.IsOnline && openSession is null)
        {
            store.AddSession(CourierAvailabilitySession.Open(profile.Id, profile.AccountId, now));
        }
        else if (!request.IsOnline && openSession is not null)
        {
            openSession.Close(now);
        }

        await store.SaveChangesAsync(cancellationToken);
        return CourierMap.Profile(profile);
    }
}

public sealed record GetMyCourierIndicatorsQuery : IQuery<CourierIndicatorsDto>;

internal sealed class GetMyCourierIndicatorsHandler(ICouriersStore store, ICurrentUser user, IClock clock)
    : IQueryHandler<GetMyCourierIndicatorsQuery, CourierIndicatorsDto>
{
    public async Task<Result<CourierIndicatorsDto>> Handle(GetMyCourierIndicatorsQuery request, CancellationToken cancellationToken)
    {
        var profile = await store.GetByAccountAsync(user.UserId!.Value, cancellationToken);
        if (profile is null)
        {
            return CouriersErrors.ProfileNotFound;
        }

        var now = clock.UtcNow;
        var sessions = await store.ListSessionsSinceAsync(profile.Id, now.AddDays(-30), cancellationToken);
        var onlineSeconds = sessions.Sum(s => s.DurationSeconds(now));

        return new CourierIndicatorsDto(
            profile.CompletedDeliveriesCount,
            profile.OffersReceivedCount,
            profile.OffersAcceptedCount,
            profile.AcceptanceRate(),
            profile.CancelledAfterAcceptCount,
            profile.RatingAverage,
            Math.Round(onlineSeconds / 3600.0, 2),
            Math.Round(profile.TotalDeliverySeconds / 3600.0, 2));
    }
}

// ---------- Backoffice (/api/v1/admin/couriers/*) ----------

public sealed record ListAdminCouriersQuery(string? Status, string? City) : IQuery<IReadOnlyList<CourierProfileDto>>;

internal sealed class ListAdminCouriersHandler(ICouriersStore store, ICurrentUser user)
    : IQueryHandler<ListAdminCouriersQuery, IReadOnlyList<CourierProfileDto>>
{
    public async Task<Result<IReadOnlyList<CourierProfileDto>>> Handle(ListAdminCouriersQuery request, CancellationToken cancellationToken)
    {
        if (!user.HasPermission(CouriersPermissions.Review) && !user.HasPermission(CouriersPermissions.Manage))
        {
            return Error.Forbidden("couriers.forbidden", "Sua conta não tem permissão para revisar entregadores.");
        }

        var status = CourierMap.ParseStatus(request.Status);
        var list = await store.ListAsync(status, request.City, cancellationToken);
        return list.Select(CourierMap.Profile).ToList();
    }
}

public sealed record GetCourierDocumentFileQuery(Guid ProfileId, Guid DocumentId) : IQuery<string>;

internal sealed class GetCourierDocumentFileHandler(ICouriersStore store, ICurrentUser user)
    : IQueryHandler<GetCourierDocumentFileQuery, string>
{
    public async Task<Result<string>> Handle(GetCourierDocumentFileQuery request, CancellationToken cancellationToken)
    {
        var profile = await store.GetByIdAsync(request.ProfileId, cancellationToken);
        if (profile is null)
        {
            return CouriersErrors.ProfileNotFound;
        }

        var isReviewer = user.HasPermission(CouriersPermissions.Review) || user.HasPermission(CouriersPermissions.Manage);
        if (!isReviewer && profile.AccountId != user.UserId)
        {
            return CouriersErrors.ProfileNotFound;
        }

        var doc = profile.Documents.SingleOrDefault(d => d.Id == request.DocumentId);
        return doc is null ? CouriersErrors.DocumentNotFound : doc.FileKey;
    }
}

public sealed record ApproveCourierCommand(Guid ProfileId) : ICommand<CourierProfileDto>;

internal sealed class ApproveCourierHandler(ICouriersStore store, ICurrentUser user, IAuditTrail audit, IClock clock)
    : ICommandHandler<ApproveCourierCommand, CourierProfileDto>
{
    public async Task<Result<CourierProfileDto>> Handle(ApproveCourierCommand request, CancellationToken cancellationToken)
    {
        if (!user.HasPermission(CouriersPermissions.Review) && !user.HasPermission(CouriersPermissions.Manage))
        {
            return Error.Forbidden("couriers.forbidden", "Sua conta não tem permissão para aprovar entregadores.");
        }

        var profile = await store.GetByIdAsync(request.ProfileId, cancellationToken);
        if (profile is null)
        {
            return CouriersErrors.ProfileNotFound;
        }

        var res = profile.Approve(clock.UtcNow);
        if (res.IsFailure)
        {
            return res.Error;
        }

        audit.Record(new AuditChange(null, "courier_profile", profile.Id, "couriers.approved"));
        await store.SaveChangesAsync(cancellationToken);
        return CourierMap.Profile(profile);
    }
}

public sealed record RejectCourierCommand(Guid ProfileId, string Reason) : ICommand<CourierProfileDto>;

internal sealed class RejectCourierHandler(ICouriersStore store, ICurrentUser user, IAuditTrail audit, IClock clock)
    : ICommandHandler<RejectCourierCommand, CourierProfileDto>
{
    public async Task<Result<CourierProfileDto>> Handle(RejectCourierCommand request, CancellationToken cancellationToken)
    {
        if (!user.HasPermission(CouriersPermissions.Review) && !user.HasPermission(CouriersPermissions.Manage))
        {
            return Error.Forbidden("couriers.forbidden", "Sua conta não tem permissão para recusar entregadores.");
        }

        var profile = await store.GetByIdAsync(request.ProfileId, cancellationToken);
        if (profile is null)
        {
            return CouriersErrors.ProfileNotFound;
        }

        var now = clock.UtcNow;
        var res = profile.Reject(request.Reason, now);
        if (res.IsFailure)
        {
            return res.Error;
        }

        var open = await store.GetOpenSessionAsync(profile.Id, cancellationToken);
        open?.Close(now);

        audit.Record(new AuditChange(null, "courier_profile", profile.Id, "couriers.rejected", After: new Dictionary<string, string?> { ["reason"] = profile.RejectionReason }));
        await store.SaveChangesAsync(cancellationToken);
        return CourierMap.Profile(profile);
    }
}

public sealed record SuspendCourierCommand(Guid ProfileId, string Reason) : ICommand<CourierProfileDto>;

internal sealed class SuspendCourierHandler(ICouriersStore store, ICurrentUser user, IAuditTrail audit, IEventBus bus, IClock clock)
    : ICommandHandler<SuspendCourierCommand, CourierProfileDto>
{
    public async Task<Result<CourierProfileDto>> Handle(SuspendCourierCommand request, CancellationToken cancellationToken)
    {
        if (!user.HasPermission(CouriersPermissions.Manage))
        {
            return Error.Forbidden("couriers.forbidden", "Sua conta não tem permissão para suspender entregadores.");
        }

        var profile = await store.GetByIdAsync(request.ProfileId, cancellationToken);
        if (profile is null)
        {
            return CouriersErrors.ProfileNotFound;
        }

        var now = clock.UtcNow;
        var res = profile.SuspendManual(request.Reason, now);
        if (res.IsFailure)
        {
            return res.Error;
        }

        var open = await store.GetOpenSessionAsync(profile.Id, cancellationToken);
        open?.Close(now);

        audit.Record(new AuditChange(null, "courier_profile", profile.Id, "couriers.suspended_manual", After: new Dictionary<string, string?> { ["reason"] = profile.RejectionReason }));
        bus.Publish(new CourierSuspendedIntegrationEvent(profile.Id, profile.AccountId, profile.RejectionReason ?? "Suspensão manual"));
        await store.SaveChangesAsync(cancellationToken);
        return CourierMap.Profile(profile);
    }
}

public sealed record ProcessCourierExpirationsCommand : ICommand<CourierExpirationsResultDto>;

internal sealed class ProcessCourierExpirationsHandler(
    ICouriersStore store,
    IAuditTrail audit,
    IEventBus bus,
    IClock clock,
    ILogger<ProcessCourierExpirationsHandler> logger) : ICommandHandler<ProcessCourierExpirationsCommand, CourierExpirationsResultDto>
{
    public async Task<Result<CourierExpirationsResultDto>> Handle(ProcessCourierExpirationsCommand request, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var approved = await store.ListApprovedWithDocumentsAsync(cancellationToken);
        var suspended = 0;

        foreach (var profile in approved)
        {
            if (profile.SuspendIfDocumentExpired(now))
            {
                var open = await store.GetOpenSessionAsync(profile.Id, cancellationToken);
                open?.Close(now);
                audit.Record(new AuditChange(
                    null,
                    "courier_profile",
                    profile.Id,
                    "couriers.suspended_document_expired",
                    After: new Dictionary<string, string?> { ["reason"] = profile.RejectionReason }));
                bus.Publish(new CourierSuspendedIntegrationEvent(profile.Id, profile.AccountId, profile.RejectionReason ?? "Documento vencido"));
                suspended++;
            }
        }

        if (suspended > 0)
        {
            await store.SaveChangesAsync(cancellationToken);
            logger.LogInformation("RN-LOG-07: {Count} entregador(es) suspenso(s) por documento vencido", suspended);
        }

        return new CourierExpirationsResultDto(suspended);
    }
}
