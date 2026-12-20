using FluentValidation;
using MediatR;
using PayPulse.Application.Common.Interfaces;
using PayPulse.Application.Common.Models;
using PayPulse.Domain.Entities;
using PayPulse.Domain.Enums;
using PayPulse.Domain.Exceptions;

namespace PayPulse.Application.Features.Payments;

public sealed record PaymentDto(
    Guid Id,
    Guid MerchantId,
    string MerchantName,
    decimal Amount,
    string Currency,
    decimal FeeAmount,
    decimal NetAmount,
    string Status,
    string Method,
    string CustomerEmail,
    string? CustomerName,
    string? Description,
    string IdempotencyKey,
    string? ExternalReference,
    string? FailureReason,
    DateTime CreatedAtUtc);

public sealed record ProcessPaymentCommand(
    Guid MerchantId,
    decimal Amount,
    string Currency,
    string CustomerEmail,
    string? CustomerName,
    string? Description,
    PaymentMethodType Method,
    string IdempotencyKey) : IRequest<PaymentDto>;

public sealed class ProcessPaymentCommandValidator : AbstractValidator<ProcessPaymentCommand>
{
    public ProcessPaymentCommandValidator()
    {
        RuleFor(x => x.MerchantId).NotEmpty();
        RuleFor(x => x.Amount).GreaterThan(0.50m).LessThanOrEqualTo(1_000_000m);
        RuleFor(x => x.Currency).NotEmpty().Length(3);
        RuleFor(x => x.CustomerEmail).NotEmpty().EmailAddress();
        RuleFor(x => x.IdempotencyKey).NotEmpty().MaximumLength(128);
    }
}

public sealed class ProcessPaymentCommandHandler(
    IApplicationDbContext db,
    IPaymentGateway paymentGateway,
    ILedgerService ledger,
    ICacheService cache)
    : IRequestHandler<ProcessPaymentCommand, PaymentDto>
{
    public async Task<PaymentDto> Handle(ProcessPaymentCommand request, CancellationToken cancellationToken)
    {
        var existing = await db.FirstOrDefaultAsync(
            db.Payments.Where(p => p.IdempotencyKey == request.IdempotencyKey),
            cancellationToken);

        var merchant = await db.FirstOrDefaultAsync(
            db.Merchants.Where(m => m.Id == request.MerchantId),
            cancellationToken)
            ?? throw new FintechDomainException($"Merchant '{request.MerchantId}' not found.");

        if (existing is not null)
        {
            return ToDto(existing, merchant.BusinessName);
        }

        var (fee, net) = merchant.CalculateFees(request.Amount);
        var payment = Payment.Create(
            merchant.Id,
            request.Amount,
            request.Currency,
            fee,
            net,
            request.IdempotencyKey,
            request.CustomerEmail,
            request.Method,
            request.CustomerName,
            request.Description);

        db.Add(payment);
        await db.SaveChangesAsync(cancellationToken);

        var gatewayResult = await paymentGateway.ChargeAsync(
            new PaymentGatewayRequest(
                payment.Amount,
                payment.Currency,
                payment.CustomerEmail,
                payment.Description,
                payment.IdempotencyKey),
            cancellationToken);

        if (gatewayResult.Succeeded)
        {
            payment.MarkSucceeded(gatewayResult.ExternalReference ?? $"ch_sim_{Guid.NewGuid():N}");
            await db.SaveChangesAsync(cancellationToken);

            await ledger.PostPaymentSuccessAsync(payment, merchant, cancellationToken);
        }
        else
        {
            payment.MarkFailed(gatewayResult.FailureReason ?? "Card declined by issuer.");
            await db.SaveChangesAsync(cancellationToken);
        }

        cache.InvalidateByPrefix("dashboard:");
        return ToDto(payment, merchant.BusinessName);
    }

    internal static PaymentDto ToDto(Payment p, string merchantName) => new(
        p.Id,
        p.MerchantId,
        merchantName,
        p.Amount,
        p.Currency,
        p.FeeAmount,
        p.NetAmount,
        p.Status.ToString(),
        p.Method.ToString(),
        p.CustomerEmail,
        p.CustomerName,
        p.Description,
        p.IdempotencyKey,
        p.ExternalReference,
        p.FailureReason,
        p.CreatedAtUtc);
}

public sealed record RefundPaymentCommand(Guid PaymentId) : IRequest<PaymentDto>;

public sealed class RefundPaymentCommandHandler(
    IApplicationDbContext db,
    ILedgerService ledger,
    ICacheService cache)
    : IRequestHandler<RefundPaymentCommand, PaymentDto>
{
    public async Task<PaymentDto> Handle(RefundPaymentCommand request, CancellationToken cancellationToken)
    {
        var payment = await db.FirstOrDefaultAsync(
            db.Payments.Where(p => p.Id == request.PaymentId),
            cancellationToken)
            ?? throw new FintechDomainException($"Payment '{request.PaymentId}' not found.");

        var merchant = await db.FirstOrDefaultAsync(
            db.Merchants.Where(m => m.Id == payment.MerchantId),
            cancellationToken)
            ?? throw new FintechDomainException($"Merchant '{payment.MerchantId}' not found.");

        payment.MarkRefunded();
        await db.SaveChangesAsync(cancellationToken);

        await ledger.PostRefundAsync(payment, merchant, cancellationToken);
        cache.InvalidateByPrefix("dashboard:");

        return ProcessPaymentCommandHandler.ToDto(payment, merchant.BusinessName);
    }
}

public sealed record GetPaymentsQuery(
    Guid? MerchantId = null,
    TransactionStatus? Status = null,
    int Page = 1,
    int PageSize = 10) : IRequest<PagedResult<PaymentDto>>;

public sealed class GetPaymentsQueryHandler(IApplicationDbContext db)
    : IRequestHandler<GetPaymentsQuery, PagedResult<PaymentDto>>
{
    public async Task<PagedResult<PaymentDto>> Handle(GetPaymentsQuery request, CancellationToken cancellationToken)
    {
        var (page, pageSize) = PagedResult<PaymentDto>.Normalize(request.Page, request.PageSize);

        var query = db.Payments;
        if (request.MerchantId.HasValue)
            query = query.Where(p => p.MerchantId == request.MerchantId.Value);
        if (request.Status.HasValue)
            query = query.Where(p => p.Status == request.Status.Value);

        var totalCount = await db.CountAsync(query, cancellationToken);

        // Database-side pagination using composite index (MerchantId, CreatedAtUtc)
        var pageItems = await db.ToListAsync(
            query.OrderByDescending(p => p.CreatedAtUtc)
                 .Skip((page - 1) * pageSize)
                 .Take(pageSize),
            cancellationToken);

        // Batch-load ONLY the merchants referenced on this page (prevents N+1 & full-table scan)
        var merchantIds = pageItems.Select(p => p.MerchantId).Distinct().ToList();
        var merchants = merchantIds.Count == 0
            ? []
            : await db.ToListAsync(db.Merchants.Where(m => merchantIds.Contains(m.Id)), cancellationToken);
        var merchantMap = merchants.ToDictionary(m => m.Id, m => m.BusinessName);

        var dtos = pageItems
            .Select(p => ProcessPaymentCommandHandler.ToDto(p, merchantMap.GetValueOrDefault(p.MerchantId, "Unknown")))
            .ToList();

        return new PagedResult<PaymentDto>(dtos, page, pageSize, totalCount);
    }
}
