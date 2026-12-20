using FluentValidation;
using MediatR;
using PayPulse.Application.Common.Interfaces;
using PayPulse.Application.Features.Payments;
using PayPulse.Domain.Entities;
using PayPulse.Domain.Enums;
using PayPulse.Domain.Exceptions;

namespace PayPulse.Application.Features.Paymob;

public sealed record PaymobCheckoutDto(
    PaymentDto Payment,
    string IntentionId,
    string ClientSecret,
    string CheckoutUrl,
    string Mode);

public sealed record PaymobWebhookResultDto(
    Guid PaymentId,
    string Status,
    bool HmacVerified,
    bool LedgerPosted,
    bool AlreadyProcessed,
    string ComputedHmacPreview,
    string Message);

public sealed record InitiatePaymobCheckoutCommand(
    Guid MerchantId,
    decimal Amount,
    string Currency,
    string CustomerEmail,
    string FirstName,
    string LastName,
    string PhoneNumber,
    string? Description,
    bool UseMobileWallet,
    string IdempotencyKey) : IRequest<PaymobCheckoutDto>;

public sealed class InitiatePaymobCheckoutCommandValidator : AbstractValidator<InitiatePaymobCheckoutCommand>
{
    public InitiatePaymobCheckoutCommandValidator()
    {
        RuleFor(x => x.MerchantId).NotEmpty();
        RuleFor(x => x.Amount).GreaterThanOrEqualTo(1m).LessThanOrEqualTo(5_000_000m);
        RuleFor(x => x.Currency).NotEmpty().Length(3);
        RuleFor(x => x.CustomerEmail).NotEmpty().EmailAddress();
        RuleFor(x => x.FirstName).NotEmpty().MaximumLength(60);
        RuleFor(x => x.LastName).NotEmpty().MaximumLength(60);
        RuleFor(x => x.PhoneNumber).NotEmpty().MaximumLength(25);
        RuleFor(x => x.IdempotencyKey).NotEmpty().MaximumLength(128);
    }
}

public sealed class InitiatePaymobCheckoutCommandHandler(
    IApplicationDbContext db,
    IPaymobService paymobService)
    : IRequestHandler<InitiatePaymobCheckoutCommand, PaymobCheckoutDto>
{
    public async Task<PaymobCheckoutDto> Handle(InitiatePaymobCheckoutCommand request, CancellationToken cancellationToken)
    {
        var merchant = await db.FirstOrDefaultAsync(
            db.Merchants.Where(m => m.Id == request.MerchantId),
            cancellationToken)
            ?? throw new FintechDomainException($"Merchant '{request.MerchantId}' not found.");

        var existing = await db.FirstOrDefaultAsync(
            db.Payments.Where(p => p.IdempotencyKey == request.IdempotencyKey),
            cancellationToken);

        Payment payment;
        if (existing is not null)
        {
            payment = existing;
        }
        else
        {
            var (fee, net) = merchant.CalculateFees(request.Amount);
            payment = Payment.Create(
                merchant.Id,
                request.Amount,
                request.Currency,
                fee,
                net,
                request.IdempotencyKey,
                request.CustomerEmail,
                request.UseMobileWallet ? PaymentMethodType.PaymobWallet : PaymentMethodType.PaymobCard,
                $"{request.FirstName} {request.LastName}".Trim(),
                request.Description ?? "Paymob Unified Checkout Payment");

            db.Add(payment);
            await db.SaveChangesAsync(cancellationToken);
        }

        var intention = await paymobService.CreateIntentionAsync(
            new PaymobIntentionRequest(
                payment.Id,
                payment.Amount,
                payment.Currency,
                payment.CustomerEmail,
                request.FirstName,
                request.LastName,
                request.PhoneNumber,
                payment.Description,
                request.UseMobileWallet),
            cancellationToken);

        payment.AttachExternalReference(intention.IntentionId);
        await db.SaveChangesAsync(cancellationToken);

        return new PaymobCheckoutDto(
            ProcessPaymentCommandHandler.ToDto(payment, merchant.BusinessName),
            intention.IntentionId,
            intention.ClientSecret,
            intention.CheckoutUrl,
            intention.Mode);
    }
}

public sealed record HandlePaymobWebhookCommand(
    PaymobWebhookPayload Payload,
    string ReceivedHmac) : IRequest<PaymobWebhookResultDto>;

public sealed class HandlePaymobWebhookCommandHandler(
    IApplicationDbContext db,
    IPaymobService paymobService,
    ILedgerService ledger,
    ICacheService cache)
    : IRequestHandler<HandlePaymobWebhookCommand, PaymobWebhookResultDto>
{
    public async Task<PaymobWebhookResultDto> Handle(HandlePaymobWebhookCommand request, CancellationToken cancellationToken)
    {
        var obj = request.Payload.Obj;

        // 1. Strict Paymob HMAC-SHA512 cryptographic signature verification
        if (!paymobService.VerifyHmac(obj, request.ReceivedHmac))
        {
            throw new FintechDomainException("Invalid Paymob HMAC-SHA512 signature! Webhook rejected for security.");
        }

        var hmacPreview = request.ReceivedHmac.Length > 16
            ? $"{request.ReceivedHmac[..16]}...{request.ReceivedHmac[^8..]}"
            : request.ReceivedHmac;

        // 2. Locate Payment via Paymob special_reference -> order.merchant_order_id
        var specialRef = obj.Order?.MerchantOrderId;
        Payment? payment = null;
        if (Guid.TryParse(specialRef, out var paymentId))
        {
            payment = await db.FirstOrDefaultAsync(
                db.Payments.Where(p => p.Id == paymentId),
                cancellationToken);
        }

        if (payment is null)
            throw new FintechDomainException($"Paymob webhook payment reference '{specialRef}' was not found.");

        // 3. Idempotent Webhook Handling (Paymob may retry callbacks multiple times)
        if (payment.Status == TransactionStatus.Succeeded)
        {
            return new PaymobWebhookResultDto(
                payment.Id,
                payment.Status.ToString(),
                HmacVerified: true,
                LedgerPosted: false,
                AlreadyProcessed: true,
                hmacPreview,
                "Webhook already processed earlier — skipped duplicate ledger posting safely.");
        }

        var merchant = await db.FirstOrDefaultAsync(
            db.Merchants.Where(m => m.Id == payment.MerchantId),
            cancellationToken)
            ?? throw new FintechDomainException($"Merchant '{payment.MerchantId}' not found.");

        if (obj.Success && !obj.Pending && !obj.ErrorOccured)
        {
            payment.MarkSucceeded($"paymob_tx_{obj.Id}");
            await db.SaveChangesAsync(cancellationToken);

            // 4. Settle into multi-currency Double-Entry Ledger
            await ledger.PostPaymentSuccessAsync(payment, merchant, cancellationToken);
            cache.InvalidateByPrefix("dashboard:");

            return new PaymobWebhookResultDto(
                payment.Id,
                payment.Status.ToString(),
                HmacVerified: true,
                LedgerPosted: true,
                AlreadyProcessed: false,
                hmacPreview,
                $"Paymob transaction #{obj.Id} verified via HMAC-SHA512 and settled into {payment.Currency} Double-Entry Ledger.");
        }

        if (!obj.Pending)
        {
            payment.MarkFailed($"Paymob declined transaction #{obj.Id} (error_occured={obj.ErrorOccured}).");
            await db.SaveChangesAsync(cancellationToken);

            return new PaymobWebhookResultDto(
                payment.Id,
                payment.Status.ToString(),
                HmacVerified: true,
                LedgerPosted: false,
                AlreadyProcessed: false,
                hmacPreview,
                $"Paymob transaction #{obj.Id} marked as Failed (no ledger entry posted).");
        }

        return new PaymobWebhookResultDto(
            payment.Id,
            payment.Status.ToString(),
            HmacVerified: true,
            LedgerPosted: false,
            AlreadyProcessed: false,
            hmacPreview,
            "Paymob transaction is still pending.");
    }
}

public sealed record SimulatePaymobWebhookCommand(Guid PaymentId, bool Succeed = true) : IRequest<PaymobWebhookResultDto>;

public sealed class SimulatePaymobWebhookCommandHandler(
    IApplicationDbContext db,
    IPaymobService paymobService,
    ISender sender)
    : IRequestHandler<SimulatePaymobWebhookCommand, PaymobWebhookResultDto>
{
    public async Task<PaymobWebhookResultDto> Handle(SimulatePaymobWebhookCommand request, CancellationToken cancellationToken)
    {
        var payment = await db.FirstOrDefaultAsync(
            db.Payments.Where(p => p.Id == request.PaymentId),
            cancellationToken)
            ?? throw new FintechDomainException($"Payment '{request.PaymentId}' not found.");

        var isWallet = payment.Method == PaymentMethodType.PaymobWallet;
        var txObj = new PaymobTransactionObj
        {
            Id = Random.Shared.NextInt64(100_000_000, 999_999_999),
            Pending = false,
            AmountCents = (long)Math.Round(payment.Amount * 100m, MidpointRounding.AwayFromZero),
            Success = request.Succeed,
            ErrorOccured = !request.Succeed,
            Is3DSecure = !isWallet,
            IsStandalonePayment = true,
            IntegrationId = isWallet ? 4500002 : 4500001,
            Owner = 987654,
            CreatedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.ffffff"),
            Currency = payment.Currency,
            Order = new PaymobOrderObj
            {
                Id = Random.Shared.NextInt64(200_000_000, 899_999_999),
                MerchantOrderId = payment.Id.ToString()
            },
            SourceData = new PaymobSourceDataObj
            {
                Pan = isWallet ? "01010101010" : "2346",
                Type = isWallet ? "wallet" : "card",
                SubType = isWallet ? "VodafoneCash" : "MasterCard"
            }
        };

        // Sign with genuine Paymob HMAC-SHA512 algorithm and pass through the real webhook handler!
        var signedHmac = paymobService.ComputeHmac(txObj);
        var payload = new PaymobWebhookPayload { Type = "TRANSACTION", Obj = txObj };

        return await sender.Send(new HandlePaymobWebhookCommand(payload, signedHmac), cancellationToken);
    }
}
