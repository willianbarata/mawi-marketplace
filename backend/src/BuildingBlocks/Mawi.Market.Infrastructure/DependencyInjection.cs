using Microsoft.Extensions.DependencyInjection;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Infrastructure.Outbox;
using Mawi.Market.SharedKernel.Time;

namespace Mawi.Market.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddMarketInfrastructure(this IServiceCollection services)
    {
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<OutboxNotifier>();
        services.AddScoped<SellerContext>();
        services.AddScoped<ISellerContext>(sp => sp.GetRequiredService<SellerContext>());
        services.AddScoped<ISellerContextSetter>(sp => sp.GetRequiredService<SellerContext>());
        services.AddScoped<EventBus>();
        services.AddScoped<IEventBus>(sp => sp.GetRequiredService<EventBus>());
        return services;
    }
}
