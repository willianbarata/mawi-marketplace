namespace Mawi.Market.Modules.Notifications.Contracts;

public static class NotificationsModuleInfo
{
    public const string Code = "notifications";
    public const string Schema = "notifications";
}

/// <summary>Tipos de push transacional suportados (SPEC-RT-001 RN-RT-04).</summary>
public static class NotificationTypes
{
    public const string OrderPlaced = "order_placed";
    public const string OrderAccepted = "order_accepted";
    public const string OrderRejected = "order_rejected";
    public const string OrderOutForDelivery = "order_out_for_delivery";
    public const string OrderDelivered = "order_delivered";
    public const string CourierAssigned = "courier_assigned";
    public const string SubstitutionProposed = "substitution_proposed";
    public const string ListingPriceDropped = "listing_price_dropped";
    public const string SavedSearchMatch = "saved_search_match";

    public static readonly IReadOnlyList<string> All =
    [
        OrderPlaced,
        OrderAccepted,
        OrderRejected,
        OrderOutForDelivery,
        OrderDelivered,
        CourierAssigned,
        SubstitutionProposed,
        ListingPriceDropped,
        SavedSearchMatch,
    ];

    public static bool CanDisable(string type) => type != OrderPlaced;
}

/// <summary>Envio de notificação push para uma conta específica respeitando preferências (SPEC-CLS-002).</summary>
public interface IAccountPushNotifier
{
    Task NotifyAccountAsync(
        Guid accountId,
        string type,
        string title,
        string body,
        IReadOnlyDictionary<string, string> data,
        CancellationToken cancellationToken);
}

public static class DevicePlatforms
{
    public const string Ios = "ios";
    public const string Android = "android";
    public const string Web = "web";

    public static readonly IReadOnlyCollection<string> All = [Ios, Android, Web];
}
