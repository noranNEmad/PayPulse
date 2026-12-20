using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PayPulse.Application.Common.Interfaces;
using PayPulse.Infrastructure.Persistence;
using PayPulse.Infrastructure.Security;
using PayPulse.Infrastructure.Services;
using StackExchange.Redis;

namespace PayPulse.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddMemoryCache();
        services.AddSingleton<ICacheService, MemoryCacheService>();
        services.AddScoped<ITenantContext, TenantContext>();

        services.AddDbContext<PayPulseDbContext>(options =>
            options.UseInMemoryDatabase("PayPulseFintechDb"));

        services.AddScoped<IApplicationDbContext>(sp => sp.GetRequiredService<PayPulseDbContext>());
        services.AddScoped<ILedgerService, DoubleEntryLedgerService>();
        services.AddScoped<IPaymentGateway, StripePaymentGateway>();

        var redisConn = configuration.GetConnectionString("Redis");
        if (!string.IsNullOrWhiteSpace(redisConn))
        {
            services.AddSingleton<IConnectionMultiplexer>(sp =>
            {
                var config = ConfigurationOptions.Parse(redisConn);
                config.AbortOnConnectFail = false;
                config.ConnectTimeout = 1000;
                return ConnectionMultiplexer.Connect(config);
            });
        }

        services.AddSingleton<IIdempotencyService>(sp =>
        {
            var logger = sp.GetRequiredService<ILogger<HybridIdempotencyService>>();
            var redis = sp.GetService<IConnectionMultiplexer>();
            return new HybridIdempotencyService(logger, redis);
        });

        return services;
    }
}
