using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PayPulse.Application.Common.Interfaces;
using PayPulse.Infrastructure.Persistence;

namespace PayPulse.API.Middleware;

/// <summary>
/// Resolves tenant identity per HTTP request from X-Merchant-Api-Key (merchant tenant)
/// or X-Admin-Api-Key (platform operations), failing closed in Production when unauthenticated.
/// </summary>
public sealed class TenantContextMiddleware(RequestDelegate next)
{
    public const string ApiKeyHeader = "X-Merchant-Api-Key";
    public const string AdminKeyHeader = "X-Admin-Api-Key";

    public async Task InvokeAsync(
        HttpContext context,
        ITenantContext tenantContext,
        PayPulseDbContext db,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var path = context.Request.Path.Value ?? string.Empty;

        // Public health probe and HMAC-authenticated Paymob webhook bypass API-key auth
        if (path.Equals("/api/health", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/api/webhooks/paymob", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/scalar", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/openapi", StringComparison.OrdinalIgnoreCase))
        {
            tenantContext.SetPlatformAdmin();
            await next(context);
            return;
        }

        // 1. Merchant Tenant API Key authentication (enforces strict RLS tenant scope)
        if (context.Request.Headers.TryGetValue(ApiKeyHeader, out var apiKeyValues))
        {
            var apiKey = apiKeyValues.ToString().Trim();
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                var merchant = await db.MerchantsSet
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .FirstOrDefaultAsync(m => m.ApiKey == apiKey && m.IsActive, context.RequestAborted);

                if (merchant is null)
                {
                    await WriteUnauthorizedAsync(context, "InvalidMerchantApiKey",
                        "The provided X-Merchant-Api-Key does not match an active merchant tenant.");
                    return;
                }

                tenantContext.SetMerchant(merchant.Id, merchant.BusinessName);
                context.Response.Headers["X-Tenant-Scope"] = $"Merchant:{merchant.Id}";
                await next(context);
                return;
            }
        }

        // 2. Platform Admin authentication (timing-safe comparison when Security:AdminApiKey is set, or required in Production)
        var configuredAdminKey = configuration["Security:AdminApiKey"];
        var requiresAdminKey = !environment.IsDevelopment() || !string.IsNullOrWhiteSpace(configuredAdminKey);

        if (requiresAdminKey)
        {
            var providedAdminKey = context.Request.Headers[AdminKeyHeader].ToString().Trim();
            if (string.IsNullOrWhiteSpace(configuredAdminKey) ||
                !TimingSafeEquals(configuredAdminKey, providedAdminKey))
            {
                await WriteUnauthorizedAsync(context, "AuthenticationRequired",
                    "Provide a valid X-Merchant-Api-Key or X-Admin-Api-Key header.");
                return;
            }
        }

        tenantContext.SetPlatformAdmin();
        context.Response.Headers["X-Tenant-Scope"] = "PlatformAdmin";
        await next(context);
    }

    private static bool TimingSafeEquals(string expected, string provided)
    {
        var a = Encoding.UTF8.GetBytes(expected);
        var b = Encoding.UTF8.GetBytes(provided);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    private static async Task WriteUnauthorizedAsync(HttpContext context, string error, string message)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsync(JsonSerializer.Serialize(new { error, message }), context.RequestAborted);
    }
}
