using MediatR;
using PayPulse.API.Middleware;
using PayPulse.Application.Common.Interfaces;
using PayPulse.Application.Features.Ledger;
using PayPulse.Application.Features.Merchants;
using PayPulse.Application.Features.Payments;
using PayPulse.Application.Features.Paymob;
using PayPulse.Domain.Enums;

namespace PayPulse.API.Endpoints;

public sealed record CreatePaymentRequest(
    Guid MerchantId,
    decimal Amount,
    string Currency,
    string CustomerEmail,
    string? CustomerName,
    string? Description,
    PaymentMethodType Method = PaymentMethodType.CreditCard,
    string? IdempotencyKey = null);

public sealed record CreatePaymobCheckoutRequest(
    Guid MerchantId,
    decimal Amount,
    string Currency,
    string CustomerEmail,
    string FirstName,
    string LastName,
    string PhoneNumber,
    string? Description,
    bool UseMobileWallet = false,
    string? IdempotencyKey = null);

public sealed record SimulatePaymobWebhookRequest(bool Succeed = true);

public static class PayPulseEndpoints
{
    public static void MapPayPulseEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/health", () => Results.Ok(new
        {
            status = "Healthy",
            service = "PayPulse Fintech Engine",
            version = "1.0.0",
            timestampUtc = DateTime.UtcNow
        })).WithTags("System");

        // Row-Level Security (RLS) Live Status & Policy Inventory
        api.MapGet("/security/rls-status", (ITenantContext tenant) => Results.Ok(new RlsStatusDto(
            IsActive: true,
            CurrentScope: tenant.ScopeMode,
            CurrentMerchantId: tenant.MerchantId,
            CurrentMerchantName: tenant.MerchantName,
            DatabaseProvider: "EF Core Global Query Filters + PostgreSQL SQL RLS (sql/001_enable_rls.sql)",
            SqlScriptPath: "sql/001_enable_rls.sql",
            Policies:
            [
                new("MerchantsSet", true, true, false, "Id = current_merchant_id OR is_platform_admin", "EF Core QueryFilter + WriteGuard + PostgreSQL RLS"),
                new("AccountsSet", true, true, false, "MerchantId = current_merchant_id (no hard delete)", "EF Core QueryFilter + WriteGuard + PostgreSQL RLS"),
                new("PaymentsSet", true, true, false, "MerchantId = current_merchant_id (no hard delete)", "EF Core QueryFilter + WriteGuard + PostgreSQL RLS"),
                new("LedgerTransactionsSet", true, true, true, "Scoped via Merchant Accounts · UPDATE/DELETE DENIED", "EF Core QueryFilter + AppendOnly + PostgreSQL RLS"),
                new("LedgerEntriesSet", true, true, true, "Account.MerchantId = current_merchant_id · UPDATE/DELETE DENIED", "EF Core QueryFilter + AppendOnly + PostgreSQL RLS"),
                new("IdempotencyRecordsSet", true, true, false, "MerchantId = current_merchant_id + Tenant-scoped Redis key", "EF Core QueryFilter + WriteGuard + PostgreSQL RLS")
            ]))).WithTags("Security");

        // Dashboard
        api.MapGet("/dashboard/stats", async (ISender sender, CancellationToken ct) =>
            Results.Ok(await sender.Send(new GetDashboardStatsQuery(), ct)))
            .WithTags("Dashboard");

        // Merchants
        api.MapGet("/merchants", async (ISender sender, CancellationToken ct) =>
            Results.Ok(await sender.Send(new GetMerchantsQuery(), ct)))
            .WithTags("Merchants");

        api.MapPost("/merchants", async (CreateMerchantCommand command, ISender sender, CancellationToken ct) =>
        {
            var created = await sender.Send(command, ct);
            return Results.Created($"/api/merchants/{created.Id}", created);
        }).WithTags("Merchants");

        // Payments (Paginated + Optional Merchant & Status Filters)
        api.MapGet("/payments", async (
            Guid? merchantId,
            TransactionStatus? status,
            int page = 1,
            int pageSize = 10,
            ISender sender = default!,
            CancellationToken ct = default) =>
            Results.Ok(await sender.Send(new GetPaymentsQuery(merchantId, status, page, pageSize), ct)))
            .WithTags("Payments");

        api.MapPost("/payments", async (
            HttpContext http,
            CreatePaymentRequest request,
            ISender sender,
            CancellationToken ct) =>
        {
            var headerKey = http.Request.Headers[IdempotencyMiddleware.HeaderName].FirstOrDefault();
            var idemKey = !string.IsNullOrWhiteSpace(headerKey)
                ? headerKey.Trim()
                : (!string.IsNullOrWhiteSpace(request.IdempotencyKey)
                    ? request.IdempotencyKey.Trim()
                    : $"auto-{Guid.NewGuid():N}");

            var command = new ProcessPaymentCommand(
                request.MerchantId,
                request.Amount,
                request.Currency,
                request.CustomerEmail,
                request.CustomerName,
                request.Description,
                request.Method,
                idemKey);

            var result = await sender.Send(command, ct);
            return Results.Created($"/api/payments/{result.Id}", result);
        }).WithTags("Payments");

        api.MapPost("/payments/{id:guid}/refund", async (Guid id, ISender sender, CancellationToken ct) =>
            Results.Ok(await sender.Send(new RefundPaymentCommand(id), ct)))
            .WithTags("Payments");

        // Paymob Integration (Intention API v1 + Unified Checkout + HMAC-SHA512 Webhook)
        api.MapGet("/payments/paymob/config", (IPaymobService paymob) =>
            Results.Ok(paymob.GetStatus()))
            .WithTags("Paymob");

        api.MapPost("/payments/paymob/checkout", async (
            HttpContext http,
            CreatePaymobCheckoutRequest request,
            ISender sender,
            CancellationToken ct) =>
        {
            var headerKey = http.Request.Headers[IdempotencyMiddleware.HeaderName].FirstOrDefault();
            var idemKey = !string.IsNullOrWhiteSpace(headerKey)
                ? headerKey.Trim()
                : (!string.IsNullOrWhiteSpace(request.IdempotencyKey)
                    ? request.IdempotencyKey.Trim()
                    : $"paymob-{Guid.NewGuid():N}");

            var command = new InitiatePaymobCheckoutCommand(
                request.MerchantId,
                request.Amount,
                request.Currency,
                request.CustomerEmail,
                request.FirstName,
                request.LastName,
                request.PhoneNumber,
                request.Description,
                request.UseMobileWallet,
                idemKey);

            var result = await sender.Send(command, ct);
            return Results.Created($"/api/payments/{result.Payment.Id}", result);
        }).WithTags("Paymob");

        api.MapPost("/webhooks/paymob", async (
            HttpContext http,
            PaymobWebhookPayload payload,
            ISender sender,
            CancellationToken ct) =>
        {
            var hmac = http.Request.Query["hmac"].FirstOrDefault() ?? string.Empty;
            var result = await sender.Send(new HandlePaymobWebhookCommand(payload, hmac), ct);
            return Results.Ok(result);
        }).WithTags("Paymob");

        // Security hardening: webhook simulator is strictly disabled outside Development
        if (app.Environment.IsDevelopment())
        {
            api.MapPost("/payments/paymob/{paymentId:guid}/simulate-webhook", async (
                Guid paymentId,
                SimulatePaymobWebhookRequest? request,
                ISender sender,
                CancellationToken ct) =>
            {
                var succeed = request?.Succeed ?? true;
                var result = await sender.Send(new SimulatePaymobWebhookCommand(paymentId, succeed), ct);
                return Results.Ok(result);
            }).WithTags("Paymob");
        }

        // Double-Entry Ledger
        api.MapGet("/ledger/accounts", async (ISender sender, CancellationToken ct) =>
            Results.Ok(await sender.Send(new GetAccountsQuery(), ct)))
            .WithTags("Ledger");

        api.MapGet("/ledger/transactions", async (
            int page = 1,
            int pageSize = 10,
            ISender sender = default!,
            CancellationToken ct = default) =>
            Results.Ok(await sender.Send(new GetLedgerTransactionsQuery(page, pageSize), ct)))
            .WithTags("Ledger");

        api.MapGet("/ledger/integrity", async (ILedgerService ledger, CancellationToken ct) =>
            Results.Ok(await ledger.VerifyIntegrityAsync(ct)))
            .WithTags("Ledger");
    }
}
