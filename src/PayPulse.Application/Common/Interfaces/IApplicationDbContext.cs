using PayPulse.Domain.Entities;

namespace PayPulse.Application.Common.Interfaces;

public interface IApplicationDbContext
{
    IQueryable<Merchant> Merchants { get; }
    IQueryable<Account> Accounts { get; }
    IQueryable<LedgerTransaction> LedgerTransactions { get; }
    IQueryable<LedgerEntry> LedgerEntries { get; }
    IQueryable<Payment> Payments { get; }
    IQueryable<IdempotencyRecord> IdempotencyRecords { get; }

    void Add<TEntity>(TEntity entity) where TEntity : class;
    Task<List<T>> ToListAsync<T>(IQueryable<T> query, CancellationToken cancellationToken = default);
    Task<T?> FirstOrDefaultAsync<T>(IQueryable<T> query, CancellationToken cancellationToken = default);
    Task<int> CountAsync<T>(IQueryable<T> query, CancellationToken cancellationToken = default);
    Task<decimal> SumAsync(IQueryable<decimal> query, CancellationToken cancellationToken = default);
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
