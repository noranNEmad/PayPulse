using System.Text.Json;
using PayPulse.Application.Common.Interfaces;

namespace PayPulse.API.Middleware;

public sealed class IdempotencyMiddleware(RequestDelegate next)
{
    public const string HeaderName = "Idempotency-Key";

    public async Task InvokeAsync(
        HttpContext context,
        IIdempotencyService idempotencyService,
        ITenantContext tenantContext)
    {
        if (!HttpMethods.IsPost(context.Request.Method) ||
            !context.Request.Headers.TryGetValue(HeaderName, out var keyValues))
        {
            await next(context);
            return;
        }

        var key = keyValues.ToString().Trim();
        if (string.IsNullOrWhiteSpace(key))
        {
            await next(context);
            return;
        }

        // Scope idempotency keys per tenant so one merchant can never replay another merchant's cache
        var tenantPrefix = tenantContext.IsPlatformAdmin
            ? "admin"
            : $"m:{tenantContext.MerchantId}";
        var cacheKey = $"{tenantPrefix}:{context.Request.Path}:{key}";

        // 1. Check if response was already computed & cached
        var cached = await idempotencyService.GetAsync(cacheKey, context.RequestAborted);
        if (cached is not null)
        {
            context.Response.StatusCode = cached.StatusCode;
            context.Response.ContentType = cached.ContentType;
            context.Response.Headers["X-Idempotency-Replayed"] = "true";
            context.Response.Headers["X-Idempotency-Key"] = key;
            await context.Response.WriteAsync(cached.Body, context.RequestAborted);
            return;
        }

        // 2. Acquire distributed lock to prevent concurrent race-condition double charges
        var lockAcquired = await idempotencyService.TryAcquireLockAsync(
            cacheKey,
            TimeSpan.FromSeconds(30),
            context.RequestAborted);

        if (!lockAcquired)
        {
            context.Response.StatusCode = StatusCodes.Status409Conflict;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(JsonSerializer.Serialize(new
            {
                error = "IdempotencyConflict",
                message = $"A request with Idempotency-Key '{key}' is currently in flight. Please retry shortly."
            }), context.RequestAborted);
            return;
        }

        var originalBodyStream = context.Response.Body;
        using var memoryStream = new MemoryStream();
        context.Response.Body = memoryStream;

        try
        {
            await next(context);

            memoryStream.Position = 0;
            var responseBody = await new StreamReader(memoryStream).ReadToEndAsync(context.RequestAborted);

            if (context.Response.StatusCode is >= 200 and < 300)
            {
                await idempotencyService.SetAsync(
                    cacheKey,
                    new IdempotentResponse(
                        context.Response.StatusCode,
                        responseBody,
                        context.Response.ContentType ?? "application/json"),
                    TimeSpan.FromHours(24),
                    context.RequestAborted);
            }

            context.Response.Headers["X-Idempotency-Replayed"] = "false";
            context.Response.Headers["X-Idempotency-Key"] = key;

            memoryStream.Position = 0;
            await memoryStream.CopyToAsync(originalBodyStream, context.RequestAborted);
        }
        finally
        {
            context.Response.Body = originalBodyStream;
            await idempotencyService.ReleaseLockAsync(cacheKey, context.RequestAborted);
        }
    }
}
