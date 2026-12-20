using MediatR;
using PayPulse.Application.Common.Interfaces;
using PayPulse.Application.Common.Models;
using PayPulse.Domain.Enums;

namespace PayPulse.Application.Features.Ledger;

public sealed record AccountDto(
    Guid Id,
    string AccountNumber,
    string Name,
    string Currency,
    string Type,
    string Role,
    Guid? MerchantId,
    decimal CurrentBalance,
    bool IsActive);

public sealed record LedgerEntryDto(
    Guid Id,
    Guid AccountId,
    string AccountNumber,
    string AccountName,
    decimal Amount,
    string Currency,
    string EntryType,
    string Description);

public sealed record LedgerTransactionDto(
    Guid Id,
    string ReferenceNumber,
    string Description,
    DateTime PostedAtUtc,
    Guid? RelatedPaymentId,
    decimal TotalDebit,
    decimal TotalCredit,
    bool IsBalanced,
    List<LedgerEntryDto> Entries);

public sealed record VolumePointDto(string Label, decimal Volume, decimal Fees, int Count);

public sealed record DashboardStatsDto(
    decimal GrossPaymentVolume,
    decimal NetMerchantVolume,
    decimal PlatformFeeRevenue,
    int TotalTransactions,
    int SucceededCount,
    int FailedCount,
    int RefundedCount,
    decimal SuccessRate,
    int ActiveMerchants,
    LedgerIntegrityReport LedgerIntegrity,
    List<VolumePointDto> VolumeSeries);

public sealed record GetAccountsQuery : IRequest<List<AccountDto>>;

public sealed class GetAccountsQueryHandler(IApplicationDbContext db)
    : IRequestHandler<GetAccountsQuery, List<AccountDto>>
{
    public async Task<List<AccountDto>> Handle(GetAccountsQuery request, CancellationToken cancellationToken)
    {
        var accounts = await db.ToListAsync(db.Accounts.OrderBy(a => a.AccountNumber), cancellationToken);
        return accounts.Select(a => new AccountDto(
            a.Id,
            a.AccountNumber,
            a.Name,
            a.Currency,
            a.Type.ToString(),
            a.Role.ToString(),
            a.MerchantId,
            a.CurrentBalance,
            a.IsActive)).ToList();
    }
}

public sealed record GetLedgerTransactionsQuery(int Page = 1, int PageSize = 10)
    : IRequest<PagedResult<LedgerTransactionDto>>;

public sealed class GetLedgerTransactionsQueryHandler(IApplicationDbContext db)
    : IRequestHandler<GetLedgerTransactionsQuery, PagedResult<LedgerTransactionDto>>
{
    public async Task<PagedResult<LedgerTransactionDto>> Handle(
        GetLedgerTransactionsQuery request,
        CancellationToken cancellationToken)
    {
        var (page, pageSize) = PagedResult<LedgerTransactionDto>.Normalize(request.Page, request.PageSize);

        var totalCount = await db.CountAsync(db.LedgerTransactions, cancellationToken);

        // 1. Page journal headers in DB using ix_ledger_tx_posted_desc
        var txs = await db.ToListAsync(
            db.LedgerTransactions
              .OrderByDescending(t => t.PostedAtUtc)
              .Skip((page - 1) * pageSize)
              .Take(pageSize),
            cancellationToken);

        if (txs.Count == 0)
            return new PagedResult<LedgerTransactionDto>([], page, pageSize, totalCount);

        // 2. Batch-load ONLY entries for the transactions on this page (zero N+1, zero full-table scan)
        var txIds = txs.Select(t => t.Id).ToList();
        var entries = await db.ToListAsync(
            db.LedgerEntries.Where(e => txIds.Contains(e.LedgerTransactionId)),
            cancellationToken);

        // 3. Batch-load ONLY accounts referenced by those entries
        var accountIds = entries.Select(e => e.AccountId).Distinct().ToList();
        var accounts = accountIds.Count == 0
            ? []
            : await db.ToListAsync(db.Accounts.Where(a => accountIds.Contains(a.Id)), cancellationToken);

        var accountMap = accounts.ToDictionary(a => a.Id);
        var entriesByTx = entries.GroupBy(e => e.LedgerTransactionId).ToDictionary(g => g.Key, g => g.ToList());

        var dtos = txs.Select(tx =>
        {
            var txEntries = entriesByTx.GetValueOrDefault(tx.Id, []);
            var totalDebit = txEntries.Where(e => e.Type == EntryType.Debit).Sum(e => e.Amount);
            var totalCredit = txEntries.Where(e => e.Type == EntryType.Credit).Sum(e => e.Amount);

            return new LedgerTransactionDto(
                tx.Id,
                tx.ReferenceNumber,
                tx.Description,
                tx.PostedAtUtc,
                tx.RelatedPaymentId,
                totalDebit,
                totalCredit,
                Math.Abs(totalDebit - totalCredit) <= 0.0001m,
                txEntries.Select(e =>
                {
                    accountMap.TryGetValue(e.AccountId, out var acc);
                    return new LedgerEntryDto(
                        e.Id,
                        e.AccountId,
                        acc?.AccountNumber ?? "N/A",
                        acc?.Name ?? "Unknown Account",
                        e.Amount,
                        e.Currency,
                        e.Type.ToString(),
                        e.Description);
                }).ToList());
        }).ToList();

        return new PagedResult<LedgerTransactionDto>(dtos, page, pageSize, totalCount);
    }
}

public sealed record GetDashboardStatsQuery : IRequest<DashboardStatsDto>;

public sealed class GetDashboardStatsQueryHandler(
    IApplicationDbContext db,
    ILedgerService ledger,
    ITenantContext tenant,
    ICacheService cache)
    : IRequestHandler<GetDashboardStatsQuery, DashboardStatsDto>
{
    public Task<DashboardStatsDto> Handle(GetDashboardStatsQuery request, CancellationToken cancellationToken)
    {
        // Tenant-isolated read cache (30s TTL + instant invalidation on every write)
        var cacheKey = tenant.IsPlatformAdmin
            ? "dashboard:stats:admin"
            : $"dashboard:stats:merchant:{tenant.MerchantId}";

        return cache.GetOrCreateAsync(
            cacheKey,
            ct => ComputeStatsAsync(ct),
            TimeSpan.FromSeconds(30),
            cancellationToken);
    }

    private async Task<DashboardStatsDto> ComputeStatsAsync(CancellationToken cancellationToken)
    {
        // DB-side aggregations instead of loading entire payments/merchants tables into RAM
        var succeededQuery = db.Payments.Where(p => p.Status == TransactionStatus.Succeeded);

        var total = await db.CountAsync(db.Payments, cancellationToken);
        var succeededCount = await db.CountAsync(succeededQuery, cancellationToken);
        var failedCount = await db.CountAsync(db.Payments.Where(p => p.Status == TransactionStatus.Failed), cancellationToken);
        var refundedCount = await db.CountAsync(db.Payments.Where(p => p.Status == TransactionStatus.Refunded), cancellationToken);
        var activeMerchants = await db.CountAsync(db.Merchants.Where(m => m.IsActive), cancellationToken);

        var gmv = succeededCount == 0 ? 0m : await db.SumAsync(succeededQuery.Select(p => p.Amount), cancellationToken);
        var fees = succeededCount == 0 ? 0m : await db.SumAsync(succeededQuery.Select(p => p.FeeAmount), cancellationToken);
        var net = succeededCount == 0 ? 0m : await db.SumAsync(succeededQuery.Select(p => p.NetAmount), cancellationToken);

        var successRate = total == 0 ? 100m : Math.Round((decimal)succeededCount / total * 100m, 1);
        var integrity = await ledger.VerifyIntegrityAsync(cancellationToken);

        // Fetch ONLY the last 7 days of succeeded payments for the time-series chart
        var today = DateTime.UtcNow.Date;
        var windowStart = today.AddDays(-6);
        var recentRows = await db.ToListAsync(
            succeededQuery
                .Where(p => p.CreatedAtUtc >= windowStart)
                .Select(p => new { Date = p.CreatedAtUtc.Date, p.Amount, p.FeeAmount }),
            cancellationToken);

        var byDay = recentRows
            .GroupBy(r => r.Date)
            .ToDictionary(g => g.Key, g => (Vol: g.Sum(x => x.Amount), Fees: g.Sum(x => x.FeeAmount), Count: g.Count()));

        var series = Enumerable.Range(0, 7)
            .Select(offset => today.AddDays(-6 + offset))
            .Select(day =>
            {
                byDay.TryGetValue(day, out var bucket);
                return new VolumePointDto(day.ToString("MMM dd"), bucket.Vol, bucket.Fees, bucket.Count);
            })
            .ToList();

        return new DashboardStatsDto(
            gmv,
            net,
            fees,
            total,
            succeededCount,
            failedCount,
            refundedCount,
            successRate,
            activeMerchants,
            integrity,
            series);
    }
}
