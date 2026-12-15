using Mawi.Market.SharedKernel.Events;

namespace Mawi.Market.Modules.Reviews.Contracts;

public static class ReviewsModuleInfo
{
    public const string Code = "reviews";
    public const string Schema = "reviews";
}

public static class ReviewsPermissions
{
    public const string Moderate = "reviews.moderate";
}

public static class ReviewTargets
{
    public const string Store = "store";
    public const string Courier = "courier";
}

public static class ReviewTags
{
    public const string Hot = "chegou_quente";
    public const string GoodPackaging = "embalagem_boa";
    public const string Late = "demorou";
    public const string GreatService = "otimo_atendimento";
    public const string GenerousPortion = "bem_servido";
    public const string WrongItem = "item_errado";

    public static readonly IReadOnlyList<string> All =
    [
        Hot,
        GoodPackaging,
        Late,
        GreatService,
        GenerousPortion,
        WrongItem,
    ];
}

public sealed record ReviewSubmittedIntegrationEvent(
    Guid ReviewId,
    Guid OrderId,
    Guid StoreId,
    string Target,
    Guid TargetId,
    int Rating) : IntegrationEvent(StoreId);
