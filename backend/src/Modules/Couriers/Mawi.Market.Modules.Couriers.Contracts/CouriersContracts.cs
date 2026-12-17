using Mawi.Market.SharedKernel.Events;

namespace Mawi.Market.Modules.Couriers.Contracts;

public static class CouriersModuleInfo
{
    public const string Code = "couriers";
    public const string Schema = "couriers";
}

public static class CouriersPermissions
{
    public const string Review = "couriers.review";
    public const string Manage = "couriers.manage";
}

public sealed record CourierSuspendedIntegrationEvent(
    Guid CourierProfileId,
    Guid AccountId,
    string Reason) : IntegrationEvent;

public sealed record EligibleCourierSnapshot(
    Guid ProfileId,
    Guid AccountId,
    string FullName,
    string VehicleType,
    string City,
    string State,
    double? Latitude,
    double? Longitude,
    double RatingAverage,
    double AcceptanceRate,
    int CompletedDeliveries);

public sealed record CourierProfileRef(
    Guid ProfileId,
    Guid AccountId,
    string FullName,
    string Cpf,
    string VehicleType,
    string Status,
    bool IsOnline);

/// <summary>Porta exposta por <c>couriers</c> para o motor de despacho em <c>delivery</c> (SPEC-LOG-001/002).</summary>
public interface ICourierDirectory
{
    Task<IReadOnlyList<EligibleCourierSnapshot>> ListEligibleOnlineAsync(
        string city,
        string state,
        IReadOnlyCollection<string>? vehicleTypes,
        CancellationToken cancellationToken);

    Task<CourierProfileRef?> GetByAccountAsync(Guid accountId, CancellationToken cancellationToken);

    Task RecordOfferOutcomeAsync(Guid accountId, bool accepted, CancellationToken cancellationToken);

    Task RecordDeliveryCompletedAsync(Guid accountId, int durationSeconds, CancellationToken cancellationToken);

    Task UpdateLocationAsync(Guid accountId, double latitude, double longitude, CancellationToken cancellationToken);
}
