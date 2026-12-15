using Mawi.Market.SharedKernel.Events;

namespace Mawi.Market.Modules.Template.Contracts;

public static class TemplateModuleInfo
{
    public const string Code = "template";
    public const string Schema = "template";
}

/// <summary>Evento de integração publicado para outros módulos.</summary>
public sealed record TemplateItemCreatedIntegrationEvent(Guid Seller, Guid ItemId, string Name) : IntegrationEvent(Seller);
