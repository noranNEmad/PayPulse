using FluentValidation;
using MediatR;
using PayPulse.Application.Common.Interfaces;
using PayPulse.Domain.Entities;
using PayPulse.Domain.Enums;

namespace PayPulse.Application.Features.Merchants;

public sealed record MerchantDto(
    Guid Id,
    string BusinessName,
    string Email,
    string ApiKey,
    string DefaultCurrency,
    decimal PlatformFeePercentage,
    decimal FixedFeeAmount,
    decimal AvailableBalance,
    decimal PendingBalance,
    bool IsActive,
    DateTime CreatedAtUtc);

public sealed record GetMerchantsQuery : IRequest<List<MerchantDto>>;

public sealed class GetMerchantsQueryHandler(IApplicationDbContext db)
    : IRequestHandler<GetMerchantsQuery, List<MerchantDto>>
{
    public async Task<List<MerchantDto>> Handle(GetMerchantsQuery request, CancellationToken cancellationToken)
    {
        var merchants = await db.ToListAsync(db.Merchants.OrderByDescending(m => m.CreatedAtUtc), cancellationToken);
        var accounts = await db.ToListAsync(db.Accounts.Where(a => a.MerchantId != null), cancellationToken);

        return merchants.Select(m =>
        {
            var avail = accounts.FirstOrDefault(a => a.MerchantId == m.Id && a.Role == AccountRole.MerchantAvailableBalance)?.CurrentBalance ?? 0m;
            var pending = accounts.FirstOrDefault(a => a.MerchantId == m.Id && a.Role == AccountRole.MerchantPendingSettlement)?.CurrentBalance ?? 0m;
            return new MerchantDto(
                m.Id,
                m.BusinessName,
                m.Email,
                m.ApiKey,
                m.DefaultCurrency,
                m.PlatformFeePercentage,
                m.FixedFeeAmount,
                avail,
                pending,
                m.IsActive,
                m.CreatedAtUtc);
        }).ToList();
    }
}

public sealed record CreateMerchantCommand(
    string BusinessName,
    string Email,
    string DefaultCurrency = "USD") : IRequest<MerchantDto>;

public sealed class CreateMerchantCommandValidator : AbstractValidator<CreateMerchantCommand>
{
    public CreateMerchantCommandValidator()
    {
        RuleFor(x => x.BusinessName).NotEmpty().MaximumLength(120);
        RuleFor(x => x.Email).NotEmpty().EmailAddress();
        RuleFor(x => x.DefaultCurrency).NotEmpty().Length(3);
    }
}

public sealed class CreateMerchantCommandHandler(
    IApplicationDbContext db,
    ILedgerService ledger,
    ICacheService cache)
    : IRequestHandler<CreateMerchantCommand, MerchantDto>
{
    public async Task<MerchantDto> Handle(CreateMerchantCommand request, CancellationToken cancellationToken)
    {
        var merchant = Merchant.Create(request.BusinessName, request.Email, request.DefaultCurrency);
        db.Add(merchant);
        await db.SaveChangesAsync(cancellationToken);

        await ledger.EnsurePlatformAccountsAsync(merchant.DefaultCurrency, cancellationToken);
        var (avail, pending) = await ledger.EnsureMerchantAccountsAsync(merchant, merchant.DefaultCurrency, cancellationToken);
        cache.InvalidateByPrefix("dashboard:");

        return new MerchantDto(
            merchant.Id,
            merchant.BusinessName,
            merchant.Email,
            merchant.ApiKey,
            merchant.DefaultCurrency,
            merchant.PlatformFeePercentage,
            merchant.FixedFeeAmount,
            avail.CurrentBalance,
            pending.CurrentBalance,
            merchant.IsActive,
            merchant.CreatedAtUtc);
    }
}
