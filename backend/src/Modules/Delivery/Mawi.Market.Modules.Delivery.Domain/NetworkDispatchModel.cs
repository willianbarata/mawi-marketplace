using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Modules.Delivery.Domain;

public enum DispatchJobStatus
{
    Searching = 0,
    Assigned = 1,
    NoCourierFound = 2,
    Cancelled = 3,
    FallbackOwnStore = 4,
}

public enum DispatchOfferStatus
{
    Pending = 0,
    Accepted = 1,
    Declined = 2,
    Expired = 3,
}

/// <summary>Tabela de frete da Rede MAWI por cidade (SPEC-LOG-002 RN-LOG2-01; padrão 80% entregador / 20% MAWI).</summary>
public sealed class CityNetworkTariff : Entity<Guid>
{
    public const long DefaultBaseFeeCents = 600;
    public const long DefaultPerKmCents = 150;
    public const long DefaultLargeVolumeSurchargeCents = 400;
    public const int DefaultCourierShareBps = 8000;

    private CityNetworkTariff()
    {
    }

    public string City { get; private set; } = string.Empty;

    public string State { get; private set; } = string.Empty;

    public long BaseFeeCents { get; private set; } = DefaultBaseFeeCents;

    public long PerKmCents { get; private set; } = DefaultPerKmCents;

    public long LargeVolumeSurchargeCents { get; private set; } = DefaultLargeVolumeSurchargeCents;

    /// <summary>Percentual do frete destinado ao entregador em pontos-base (8000 = 80%).</summary>
    public int CourierShareBps { get; private set; } = DefaultCourierShareBps;

    public DateTimeOffset UpdatedAt { get; private set; }

    public static CityNetworkTariff Create(
        string city,
        string state,
        long baseFeeCents,
        long perKmCents,
        long largeVolumeSurchargeCents,
        int courierShareBps,
        DateTimeOffset now) => new()
    {
        Id = Ids.New(),
        City = city.Trim(),
        State = state.Trim().ToUpperInvariant(),
        BaseFeeCents = Math.Max(0, baseFeeCents),
        PerKmCents = Math.Max(0, perKmCents),
        LargeVolumeSurchargeCents = Math.Max(0, largeVolumeSurchargeCents),
        CourierShareBps = Math.Clamp(courierShareBps, 5000, 9500),
        UpdatedAt = now,
    };

    public (long TotalFeeCents, long CourierPayoutCents, long PlatformMarginCents) Calculate(double distanceKm, bool isLargeVolume, long? orderDeliveryFeeCents = null) =>
        Calculate(distanceKm, isLargeVolume, BaseFeeCents, PerKmCents, LargeVolumeSurchargeCents, CourierShareBps, orderDeliveryFeeCents);

    public static (long TotalFeeCents, long CourierPayoutCents, long PlatformMarginCents) CalculateDefault(double distanceKm, bool isLargeVolume, long? orderDeliveryFeeCents = null) =>
        Calculate(distanceKm, isLargeVolume, DefaultBaseFeeCents, DefaultPerKmCents, DefaultLargeVolumeSurchargeCents, DefaultCourierShareBps, orderDeliveryFeeCents);

    private static (long TotalFeeCents, long CourierPayoutCents, long PlatformMarginCents) Calculate(
        double distanceKm,
        bool isLargeVolume,
        long baseFeeCents,
        long perKmCents,
        long largeVolumeSurchargeCents,
        int courierShareBps,
        long? orderDeliveryFeeCents)
    {
        var computed = baseFeeCents
            + (long)Math.Round(Math.Max(0.5, distanceKm) * perKmCents, MidpointRounding.AwayFromZero)
            + (isLargeVolume ? largeVolumeSurchargeCents : 0);
        var total = orderDeliveryFeeCents is > 0 ? Math.Max(computed, orderDeliveryFeeCents.Value) : computed;
        var payout = (long)Math.Round(total * (courierShareBps / 10_000.0), MidpointRounding.AwayFromZero);
        var margin = Math.Max(0, total - payout);
        return (total, payout, margin);
    }
}

/// <summary>Chamado de despacho na Rede MAWI para um pedido (SPEC-LOG-002).</summary>
public sealed class DispatchJob : AggregateRoot<Guid>, IOwnedBySeller
{
    private readonly List<DispatchOffer> _offers = [];

    private DispatchJob()
    {
    }

    private DispatchJob(Guid id)
        : base(id)
    {
    }

    public Guid SellerId { get; private set; }

    public Guid OrderId { get; private set; }

    public int OrderNumber { get; private set; }

    public string City { get; private set; } = string.Empty;

    public string State { get; private set; } = string.Empty;

    public string PickupStoreName { get; private set; } = string.Empty;

    public string PickupAddress { get; private set; } = string.Empty;

    public double PickupLatitude { get; private set; }

    public double PickupLongitude { get; private set; }

    public string DestinationDistrict { get; private set; } = string.Empty;

    public double DestinationLatitude { get; private set; }

    public double DestinationLongitude { get; private set; }

    public double EstimatedDistanceKm { get; private set; }

    public long DeliveryFeeCents { get; private set; }

    public long CourierPayoutCents { get; private set; }

    public long PlatformMarginCents { get; private set; }

    public bool RequiresLargeVehicle { get; private set; }

    public DispatchJobStatus Status { get; private set; }

    public Guid? AssignedCourierAccountId { get; private set; }

    public Guid? AssignedDeliveryId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset TimeoutAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyCollection<DispatchOffer> Offers => _offers;

    public static DispatchJob Create(
        Guid sellerId,
        Guid orderId,
        int orderNumber,
        string city,
        string state,
        string pickupStoreName,
        string pickupAddress,
        double pickupLat,
        double pickupLng,
        string destinationDistrict,
        double destinationLat,
        double destinationLng,
        double estimatedDistanceKm,
        long deliveryFeeCents,
        long courierPayoutCents,
        long platformMarginCents,
        bool requiresLargeVehicle,
        int timeoutMinutes,
        DateTimeOffset now) => new(Ids.New())
    {
        SellerId = sellerId,
        OrderId = orderId,
        OrderNumber = orderNumber,
        City = city.Trim(),
        State = state.Trim().ToUpperInvariant(),
        PickupStoreName = pickupStoreName.Trim(),
        PickupAddress = pickupAddress.Trim(),
        PickupLatitude = pickupLat,
        PickupLongitude = pickupLng,
        DestinationDistrict = destinationDistrict.Trim(),
        DestinationLatitude = destinationLat,
        DestinationLongitude = destinationLng,
        EstimatedDistanceKm = Math.Round(Math.Max(0.2, estimatedDistanceKm), 2),
        DeliveryFeeCents = deliveryFeeCents,
        CourierPayoutCents = courierPayoutCents,
        PlatformMarginCents = platformMarginCents,
        RequiresLargeVehicle = requiresLargeVehicle,
        Status = DispatchJobStatus.Searching,
        CreatedAt = now,
        TimeoutAt = now.AddMinutes(Math.Max(1, timeoutMinutes)),
        UpdatedAt = now,
    };

    public DispatchOffer AddOffer(Guid courierAccountId, double score, double distanceToPickupKm, int offerSeconds, DateTimeOffset now)
    {
        var offer = DispatchOffer.Create(Id, courierAccountId, score, distanceToPickupKm, CourierPayoutCents, offerSeconds, now);
        _offers.Add(offer);
        UpdatedAt = now;
        return offer;
    }

    public Result MarkAssigned(Guid courierAccountId, Guid deliveryId, DateTimeOffset now)
    {
        if (Status != DispatchJobStatus.Searching)
        {
            return DeliveryErrors.InvalidTransition;
        }

        Status = DispatchJobStatus.Assigned;
        AssignedCourierAccountId = courierAccountId;
        AssignedDeliveryId = deliveryId;
        UpdatedAt = now;
        return Result.Success();
    }

    public void MarkNoCourierFound(DateTimeOffset now)
    {
        if (Status == DispatchJobStatus.Searching)
        {
            Status = DispatchJobStatus.NoCourierFound;
            UpdatedAt = now;
        }
    }

    public Result MarkFallbackOwnStore(DateTimeOffset now)
    {
        if (Status is not (DispatchJobStatus.NoCourierFound or DispatchJobStatus.Searching))
        {
            return DeliveryErrors.NoCourierNotReached;
        }

        foreach (var offer in _offers.Where(o => o.Status == DispatchOfferStatus.Pending))
        {
            offer.Expire(now);
        }

        Status = DispatchJobStatus.FallbackOwnStore;
        UpdatedAt = now;
        return Result.Success();
    }

    public Result MarkCancelledNoCourier(DateTimeOffset now)
    {
        if (Status != DispatchJobStatus.NoCourierFound)
        {
            return DeliveryErrors.NoCourierNotReached;
        }

        Status = DispatchJobStatus.Cancelled;
        UpdatedAt = now;
        return Result.Success();
    }
}

/// <summary>Oferta sequencial de 30s enviada a um entregador (SPEC-LOG-002 RN-LOG-01/02).</summary>
public sealed class DispatchOffer : Entity<Guid>
{
    private DispatchOffer()
    {
    }

    public Guid DispatchJobId { get; private set; }

    public Guid CourierAccountId { get; private set; }

    public double Score { get; private set; }

    public double DistanceToPickupKm { get; private set; }

    public long CourierPayoutCents { get; private set; }

    public DispatchOfferStatus Status { get; private set; }

    public DateTimeOffset OfferedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? RespondedAt { get; private set; }

    public static DispatchOffer Create(
        Guid dispatchJobId,
        Guid courierAccountId,
        double score,
        double distanceToPickupKm,
        long courierPayoutCents,
        int offerSeconds,
        DateTimeOffset now) => new()
    {
        Id = Ids.New(),
        DispatchJobId = dispatchJobId,
        CourierAccountId = courierAccountId,
        Score = Math.Round(score, 4),
        DistanceToPickupKm = Math.Round(Math.Max(0, distanceToPickupKm), 2),
        CourierPayoutCents = courierPayoutCents,
        Status = DispatchOfferStatus.Pending,
        OfferedAt = now,
        ExpiresAt = now.AddSeconds(Math.Max(5, offerSeconds)),
    };

    public Result Accept(DateTimeOffset now)
    {
        if (Status != DispatchOfferStatus.Pending)
        {
            return DeliveryErrors.OfferNotPending;
        }

        if (now > ExpiresAt)
        {
            Status = DispatchOfferStatus.Expired;
            RespondedAt = now;
            return DeliveryErrors.OfferExpired;
        }

        Status = DispatchOfferStatus.Accepted;
        RespondedAt = now;
        return Result.Success();
    }

    /// <summary>Recusa livre sem punição (RN-LOG-02, CA-LOG-01).</summary>
    public Result Decline(DateTimeOffset now)
    {
        if (Status != DispatchOfferStatus.Pending)
        {
            return DeliveryErrors.OfferNotPending;
        }

        Status = DispatchOfferStatus.Declined;
        RespondedAt = now;
        return Result.Success();
    }

    public bool Expire(DateTimeOffset now)
    {
        if (Status != DispatchOfferStatus.Pending)
        {
            return false;
        }

        Status = DispatchOfferStatus.Expired;
        RespondedAt = now;
        return true;
    }
}

/// <summary>Regra pública e transparente de ordenação da fila (SPEC-LOG-002 RN-LOG-02).</summary>
public static class DispatchScorer
{
    public const double WeightProximity = 0.50;
    public const double WeightRating = 0.25;
    public const double WeightAcceptanceRate = 0.15;
    public const double WeightVehicleFit = 0.10;

    public static double HaversineKm(double lat1, double lon1, double lat2, double lon2)
    {
        const double r = 6371.0;
        var dLat = ToRad(lat2 - lat1);
        var dLon = ToRad(lon2 - lon1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
            + Math.Cos(ToRad(lat1)) * Math.Cos(ToRad(lat2)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        var c = 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        return r * c;
    }

    public static double Score(double distanceToPickupKm, double ratingAverage, double acceptanceRate, string vehicleType, bool requiresLargeVehicle)
    {
        // Proximidade: 0 km => 1.0; >= 10 km => 0.0
        var proximityScore = Math.Clamp(1.0 - (Math.Max(0, distanceToPickupKm) / 10.0), 0.0, 1.0);
        // Avaliação: 1..5 => 0..1
        var ratingScore = Math.Clamp(ratingAverage / 5.0, 0.0, 1.0);
        // Aceite últimos 30d: 0..1
        var acceptanceScore = Math.Clamp(acceptanceRate, 0.0, 1.0);
        // Compatibilidade de veículo
        var vehicleScore = requiresLargeVehicle
            ? (vehicleType == "car" ? 1.0 : 0.0)
            : vehicleType switch
            {
                "motorcycle" => 1.0,
                "bike" => 0.9,
                "car" => 0.8,
                "foot" => 0.6,
                _ => 0.5,
            };

        return (WeightProximity * proximityScore)
            + (WeightRating * ratingScore)
            + (WeightAcceptanceRate * acceptanceScore)
            + (WeightVehicleFit * vehicleScore);
    }

    /// <summary>Extrai apenas o bairro do texto do endereço para preservar privacidade (RN-LOG-01 / RN-LOG-04).</summary>
    public static string ExtractDistrict(string? addressText)
    {
        if (string.IsNullOrWhiteSpace(addressText))
        {
            return "Centro";
        }

        // Formatos comuns: "Rua X, 123 - Jardim Ipês, Cidade Exemplo - SP" ou "Rua X, 123, Jardim Ipês"
        var dashIdx = addressText.IndexOf(" - ", StringComparison.Ordinal);
        if (dashIdx >= 0)
        {
            var afterDash = addressText[(dashIdx + 3)..];
            var commaIdx = afterDash.IndexOf(',');
            var district = (commaIdx >= 0 ? afterDash[..commaIdx] : afterDash).Trim();
            if (!string.IsNullOrWhiteSpace(district) && district.Length >= 2)
            {
                return district;
            }
        }

        var parts = addressText.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length >= 3 && parts[2].Length >= 2)
        {
            return parts[2];
        }

        return "Centro";
    }

    private static double ToRad(double deg) => deg * Math.PI / 180.0;
}
