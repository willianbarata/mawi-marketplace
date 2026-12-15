using System.Collections.Concurrent;
using System.Text.Json;
using Mawi.Market.SharedKernel.Events;

namespace Mawi.Market.Infrastructure.Outbox;

/// <summary>Serialização dos eventos de integração para o Outbox.</summary>
public static class EventSerializer
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
    private static readonly ConcurrentDictionary<string, Type?> TypeCache = new();

    public static string TypeName(Type type) => $"{type.FullName}, {type.Assembly.GetName().Name}";

    public static string Serialize(IIntegrationEvent integrationEvent) =>
        JsonSerializer.Serialize(integrationEvent, integrationEvent.GetType(), Options);

    public static IIntegrationEvent? Deserialize(string typeName, string payload)
    {
        var type = TypeCache.GetOrAdd(typeName, static name => Type.GetType(name, throwOnError: false));
        return type is null ? null : (IIntegrationEvent?)JsonSerializer.Deserialize(payload, type, Options);
    }
}
