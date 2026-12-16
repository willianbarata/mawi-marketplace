using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Mawi.Market.Application;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Infrastructure;
using Mawi.Market.Infrastructure.Outbox;
using Mawi.Market.Infrastructure.Persistence;
using Mawi.Market.Modules.Notifications.Application;
using Mawi.Market.Modules.Notifications.Contracts;
using Mawi.Market.Modules.Notifications.Domain;
using Mawi.Market.Modules.Ordering.Contracts;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.Web.Http;
using Mawi.Market.Web.Modules;

namespace Mawi.Market.Modules.Notifications.Infrastructure;

/// <summary>Tokens de push, preferências e despacho de notificações em tempo real (SPEC-RT-001).</summary>
public sealed class NotificationsModule : IModule, IModuleMigrator
{
    public string Code => NotificationsModuleInfo.Code;

    public bool IsCore => true;

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<NotificationsDbContext>(
            NotificationsModuleInfo.Schema,
            sp => sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString);
        services.AddScoped<INotificationsStore, NotificationsStore>();
        services.AddScoped<NotificationDispatcher>();
        services.AddScoped<IAccountPushNotifier>(sp => sp.GetRequiredService<NotificationDispatcher>());
        services.AddScoped<IRealtimeGroupAuthorizer, RealtimeGroupAuthorizer>();
        services.AddHandlersFromAssembly(typeof(INotificationsStore).Assembly);

        var options = configuration.GetSection(NotificationsOptions.Section).Get<NotificationsOptions>() ?? new NotificationsOptions();
        services.AddSingleton(options);
        services.AddSingleton<SimulatedPushOutbox>();
        if (string.Equals(options.PushProvider, "expo", StringComparison.OrdinalIgnoreCase))
        {
            services.AddHttpClient<ExpoPushSender>(c => c.BaseAddress = new Uri("https://exp.host"));
            services.AddScoped<IPushSender>(sp => sp.GetRequiredService<ExpoPushSender>());
        }
        else
        {
            services.AddSingleton<IPushSender, SimulatedPushSender>();
        }

        if (configuration.GetValue("Outbox:Enabled", true))
        {
            services.AddSingleton<IHostedService, OutboxProcessor<NotificationsDbContext>>();
        }
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        var me = api.MapGroup("/me").WithTags("Notifications").RequireAuthorization();

        me.MapPut("/devices/{deviceId}/push-token", async (string deviceId, PushTokenBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new RegisterDeviceTokenCommand(deviceId, body.Platform, body.Token), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .WithName("RegisterPushToken");

        me.MapDelete("/devices/{deviceId}/push-token", async (string deviceId, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new RemoveDeviceTokenCommand(deviceId), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .WithName("RemovePushToken");

        me.MapGet("/notification-preferences", async (IDispatcher d, CancellationToken ct) =>
                (await d.Send(new GetNotificationPreferencesQuery(), ct)).ToHttp())
            .Produces<IReadOnlyList<NotificationPreferenceDto>>()
            .WithName("GetNotificationPreferences");

        me.MapPut("/notification-preferences", async (NotificationPreferencesBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new UpdateNotificationPreferencesCommand(body.Preferences), ct)).ToHttp())
            .Produces<IReadOnlyList<NotificationPreferenceDto>>()
            .ProducesValidationProblem()
            .WithName("UpdateNotificationPreferences");
    }

    public async Task MigrateAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<NotificationsDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
    }
}

public sealed record PushTokenBody(string Platform, string Token);

public sealed record NotificationPreferencesBody(IReadOnlyList<NotificationPreferenceInput> Preferences);

/// <summary>Schema "notifications" (SPEC-RT-001 §6.4).</summary>
public sealed class NotificationsDbContext(DbContextOptions<NotificationsDbContext> options, IServiceProvider services)
    : ModuleDbContext(options, services)
{
    public override string Schema => NotificationsModuleInfo.Schema;

    public DbSet<DeviceToken> DeviceTokens => Set<DeviceToken>();

    public DbSet<NotificationPreference> Preferences => Set<NotificationPreference>();
}

internal sealed class DeviceTokenConfiguration : IEntityTypeConfiguration<DeviceToken>
{
    public void Configure(EntityTypeBuilder<DeviceToken> builder)
    {
        builder.ToTable("device_tokens");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.DeviceId).HasMaxLength(100);
        builder.Property(x => x.Platform).HasMaxLength(20);
        builder.Property(x => x.Token).HasMaxLength(300);
        builder.HasIndex(x => new { x.AccountId, x.DeviceId }).IsUnique();
        builder.HasIndex(x => x.Token);
    }
}

internal sealed class NotificationPreferenceConfiguration : IEntityTypeConfiguration<NotificationPreference>
{
    public void Configure(EntityTypeBuilder<NotificationPreference> builder)
    {
        builder.ToTable("preferences");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Type).HasMaxLength(50);
        builder.HasIndex(x => new { x.AccountId, x.Type }).IsUnique();
    }
}

internal sealed class NotificationsStore(NotificationsDbContext db) : INotificationsStore
{
    public Task<DeviceToken?> FindTokenAsync(Guid accountId, string deviceId, CancellationToken cancellationToken) =>
        db.DeviceTokens.SingleOrDefaultAsync(t => t.AccountId == accountId && t.DeviceId == deviceId, cancellationToken);

    public async Task<IReadOnlyList<DeviceToken>> ListTokensForAccountsAsync(IReadOnlyCollection<Guid> accountIds, CancellationToken cancellationToken) =>
        await db.DeviceTokens.AsNoTracking().Where(t => accountIds.Contains(t.AccountId)).ToListAsync(cancellationToken);

    public Task DeleteTokenAsync(Guid accountId, string deviceId, CancellationToken cancellationToken) =>
        db.DeviceTokens.Where(t => t.AccountId == accountId && t.DeviceId == deviceId).ExecuteDeleteAsync(cancellationToken);

    public Task DeleteAllForAccountAsync(Guid accountId, CancellationToken cancellationToken) =>
        db.DeviceTokens.Where(t => t.AccountId == accountId).ExecuteDeleteAsync(cancellationToken);

    public Task DeleteByTokenValuesAsync(IReadOnlyCollection<string> tokens, CancellationToken cancellationToken) =>
        db.DeviceTokens.Where(t => tokens.Contains(t.Token)).ExecuteDeleteAsync(cancellationToken);

    public async Task<IReadOnlyList<NotificationPreference>> ListPreferencesAsync(Guid accountId, CancellationToken cancellationToken) =>
        await db.Preferences.Where(p => p.AccountId == accountId).ToListAsync(cancellationToken);

    public async Task<bool> IsEnabledAsync(Guid accountId, string type, CancellationToken cancellationToken)
    {
        var pref = await db.Preferences.AsNoTracking().SingleOrDefaultAsync(p => p.AccountId == accountId && p.Type == type, cancellationToken);
        return pref?.Enabled ?? true;
    }

    public void Add(DeviceToken token) => db.DeviceTokens.Add(token);

    public void Add(NotificationPreference preference) => db.Preferences.Add(preference);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}

internal sealed class RealtimeGroupAuthorizer(ISellerDirectory sellers, IOrderDeliveries orders) : IRealtimeGroupAuthorizer
{
    private static readonly string[] StoreOrderRoles =
    [
        SellerRoleNames.Owner,
        SellerRoleNames.Manager,
        SellerRoleNames.Attendant,
        SellerRoleNames.Kitchen,
    ];

    public async Task<bool> CanJoinSellerAsync(Guid accountId, Guid sellerId, CancellationToken cancellationToken)
    {
        var role = await sellers.GetRoleAsync(sellerId, accountId, cancellationToken);
        return role is not null && StoreOrderRoles.Contains(role);
    }

    public async Task<bool> CanJoinOrderAsync(Guid accountId, Guid orderId, CancellationToken cancellationToken)
    {
        var order = await orders.GetAsync(orderId, cancellationToken);
        return order is not null && order.CustomerId == accountId;
    }
}

/// <summary>Caixa de saída em memória para desenvolvimento e testes de integração (CA-RT-04/05).</summary>
public sealed class SimulatedPushOutbox
{
    private readonly ConcurrentQueue<PushMessage> _sent = new();
    private readonly ConcurrentDictionary<string, byte> _unregistered = new(StringComparer.Ordinal);

    public IReadOnlyList<PushMessage> Sent => _sent.ToArray();

    public void Record(PushMessage message) => _sent.Enqueue(message);

    public void MarkUnregistered(string token) => _unregistered[token] = 1;

    public bool IsUnregistered(string token) => _unregistered.ContainsKey(token);

    public void Clear()
    {
        while (_sent.TryDequeue(out _))
        {
        }

        _unregistered.Clear();
    }
}

internal static class PushMetrics
{
    private static readonly Meter Meter = new("Mawi.Market.Notifications");
    public static readonly Counter<long> Sent = Meter.CreateCounter<long>("notifications.push.sent");
    public static readonly Counter<long> Failed = Meter.CreateCounter<long>("notifications.push.failed");
}

internal sealed class SimulatedPushSender(SimulatedPushOutbox outbox, ILogger<SimulatedPushSender> logger) : IPushSender
{
    public Task<PushSendResult> SendAsync(PushMessage message, CancellationToken cancellationToken)
    {
        var unregistered = message.Tokens.Where(outbox.IsUnregistered).ToList();
        var delivered = message.Tokens.Where(t => !outbox.IsUnregistered(t)).ToList();
        if (delivered.Count > 0)
        {
            outbox.Record(message with { Tokens = delivered });
            PushMetrics.Sent.Add(delivered.Count);
            logger.LogInformation("Push simulado ({Priority}, som={Sound}) para {Count} aparelho(s): {Title}", message.Priority, message.Sound, delivered.Count, message.Title);
        }

        if (unregistered.Count > 0)
        {
            PushMetrics.Failed.Add(unregistered.Count);
        }

        return Task.FromResult(new PushSendResult(delivered.Count, unregistered.Count, unregistered));
    }
}

/// <summary>Adaptador Expo Push Service (SPEC-RT-001 §6.5). Usado quando Notifications:PushProvider = "expo".</summary>
internal sealed class ExpoPushSender(HttpClient http, NotificationsOptions options, ILogger<ExpoPushSender> logger) : IPushSender
{
    public async Task<PushSendResult> SendAsync(PushMessage message, CancellationToken cancellationToken)
    {
        if (message.Tokens.Count == 0)
        {
            return new PushSendResult(0, 0, []);
        }

        var payload = message.Tokens.Select(token => new
        {
            to = token,
            title = message.Title,
            body = message.Body,
            priority = message.Priority,
            sound = message.Sound ?? "default",
            channelId = message.Sound == "pedido_novo" ? "pedido_novo" : "default",
            data = message.Data,
        }).ToList();

        using var request = new HttpRequestMessage(HttpMethod.Post, "/--/api/v2/push/send")
        {
            Content = JsonContent.Create(payload),
        };
        if (!string.IsNullOrWhiteSpace(options.ExpoAccessToken))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.ExpoAccessToken);
        }

        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                PushMetrics.Failed.Add(message.Tokens.Count);
                logger.LogWarning("Expo Push retornou {StatusCode}", response.StatusCode);
                return new PushSendResult(0, message.Tokens.Count, []);
            }

            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
            var sent = 0;
            var failed = 0;
            var unregistered = new List<string>();
            if (doc.RootElement.TryGetProperty("data", out var items) && items.ValueKind == JsonValueKind.Array)
            {
                var idx = 0;
                foreach (var item in items.EnumerateArray())
                {
                    var status = item.TryGetProperty("status", out var s) ? s.GetString() : null;
                    if (status == "ok")
                    {
                        sent++;
                    }
                    else
                    {
                        failed++;
                        if (idx < message.Tokens.Count
                            && item.TryGetProperty("details", out var details)
                            && details.TryGetProperty("error", out var err)
                            && err.GetString() == "DeviceNotRegistered")
                        {
                            unregistered.Add(message.Tokens[idx]);
                        }
                    }

                    idx++;
                }
            }

            if (sent > 0)
            {
                PushMetrics.Sent.Add(sent);
            }

            if (failed > 0)
            {
                PushMetrics.Failed.Add(failed);
            }

            return new PushSendResult(sent, failed, unregistered);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            PushMetrics.Failed.Add(message.Tokens.Count);
            logger.LogWarning(ex, "Falha ao enviar push via Expo Push Service");
            return new PushSendResult(0, message.Tokens.Count, []);
        }
    }
}

internal sealed class NotificationsDbContextDesignFactory : IDesignTimeDbContextFactory<NotificationsDbContext>
{
    public NotificationsDbContext CreateDbContext(string[] args)
    {
        var services = new ServiceCollection().AddMarketInfrastructure().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<NotificationsDbContext>()
            .UseNpgsql("Host=localhost;Database=mawi_market", o => o.MigrationsHistoryTable("__ef_migrations_history", NotificationsModuleInfo.Schema).UseNetTopologySuite())
            .UseSnakeCaseNamingConvention()
            .Options;
        return new NotificationsDbContext(options, services);
    }
}
