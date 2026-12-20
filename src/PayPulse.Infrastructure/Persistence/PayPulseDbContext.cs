using Microsoft.EntityFrameworkCore;
using PayPulse.Application.Common.Interfaces;
using PayPulse.Domain.Entities;
using PayPulse.Domain.Exceptions;

namespace PayPulse.Infrastructure.Persistence;

public sealed class PayPulseDbContext(
    DbContextOptions<PayPulseDbContext> options,
    ITenantContext tenantContext)
    : DbContext(options), IApplicationDbContext
{
    private bool _bypassWriteGuard;

    private bool IsPlatformAdmin => tenantContext.IsPlatformAdmin;
    private Guid? CurrentMerchantId => tenantContext.MerchantId;

    public DbSet<Merchant> MerchantsSet => Set<Merchant>();
    public DbSet<Account> AccountsSet => Set<Account>();
    public DbSet<LedgerTransaction> LedgerTransactionsSet => Set<LedgerTransaction>();
    public DbSet<LedgerEntry> LedgerEntriesSet => Set<LedgerEntry>();
    public DbSet<Payment> PaymentsSet => Set<Payment>();
    public DbSet<IdempotencyRecord> IdempotencyRecordsSet => Set<IdempotencyRecord>();

    public IQueryable<Merchant> Merchants => MerchantsSet;
    public IQueryable<Account> Accounts => AccountsSet;
    public IQueryable<LedgerTransaction> LedgerTransactions => LedgerTransactionsSet;
    public IQueryable<LedgerEntry> LedgerEntries => LedgerEntriesSet;
    public IQueryable<Payment> Payments => PaymentsSet;
    public IQueryable<IdempotencyRecord> IdempotencyRecords => IdempotencyRecordsSet;

    public new void Add<TEntity>(TEntity entity) where TEntity : class => base.Add(entity);

    public Task<List<T>> ToListAsync<T>(IQueryable<T> query, CancellationToken cancellationToken = default)
        => EntityFrameworkQueryableExtensions.ToListAsync(query, cancellationToken);

    public Task<T?> FirstOrDefaultAsync<T>(IQueryable<T> query, CancellationToken cancellationToken = default)
        => EntityFrameworkQueryableExtensions.FirstOrDefaultAsync(query, cancellationToken);

    public Task<int> CountAsync<T>(IQueryable<T> query, CancellationToken cancellationToken = default)
        => EntityFrameworkQueryableExtensions.CountAsync(query, cancellationToken);

    public Task<decimal> SumAsync(IQueryable<decimal> query, CancellationToken cancellationToken = default)
        => EntityFrameworkQueryableExtensions.SumAsync(query, cancellationToken);

    /// <summary>
    /// Trusted internal system operation (analogous to PostgreSQL SECURITY DEFINER)
    /// used strictly by the DoubleEntryLedgerService to post balanced platform clearing + merchant entries.
    /// </summary>
    internal async Task<int> SaveChangesAsSystemAsync(CancellationToken cancellationToken = default)
    {
        _bypassWriteGuard = true;
        try
        {
            return await SaveChangesAsync(cancellationToken);
        }
        finally
        {
            _bypassWriteGuard = false;
        }
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        EnforceRowLevelSecurityOnWrites();
        return base.SaveChangesAsync(cancellationToken);
    }

    private void EnforceRowLevelSecurityOnWrites()
    {
        foreach (var entry in ChangeTracker.Entries())
        {
            // 1. Append-Only Immutability Policy on Ledger tables (matches SQL RLS USING false)
            if (entry.Entity is LedgerTransaction or LedgerEntry)
            {
                if (entry.State is EntityState.Modified or EntityState.Deleted)
                {
                    throw new RowLevelSecurityViolationException(
                        $"RLS Policy Violation: {entry.Entity.GetType().Name} is append-only immutable. UPDATE and DELETE are forbidden.");
                }
            }

            // 2. Hard-delete protection on financial records (matches SQL RLS USING false)
            if (entry.Entity is Payment or Account && entry.State == EntityState.Deleted)
            {
                throw new RowLevelSecurityViolationException(
                    $"RLS Policy Violation: Hard DELETE on {entry.Entity.GetType().Name} is prohibited for financial audit integrity.");
            }

            if (_bypassWriteGuard || IsPlatformAdmin)
                continue;

            // 3. Strict Cross-Tenant Write Isolation for Merchant-scoped requests
            switch (entry.Entity)
            {
                case Merchant m when entry.State == EntityState.Added:
                    throw new RowLevelSecurityViolationException(
                        "RLS Policy Violation: Only Platform Admin can onboard new merchants.");

                case Merchant m when m.Id != CurrentMerchantId:
                    throw new RowLevelSecurityViolationException(
                        $"RLS Policy Violation: Cross-tenant write denied on Merchant '{m.Id}'.");

                case Payment p when p.MerchantId != CurrentMerchantId:
                    throw new RowLevelSecurityViolationException(
                        $"RLS Policy Violation: Cross-tenant write denied on Payment for Merchant '{p.MerchantId}'.");

                case Account a when a.MerchantId != CurrentMerchantId:
                    throw new RowLevelSecurityViolationException(
                        $"RLS Policy Violation: Cross-tenant write denied on Account '{a.AccountNumber}'.");

                case IdempotencyRecord r when r.MerchantId != CurrentMerchantId:
                    throw new RowLevelSecurityViolationException(
                        $"RLS Policy Violation: Cross-tenant write denied on IdempotencyRecord '{r.Key}'.");
            }
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // =========================================================================
        // ROW-LEVEL SECURITY (RLS) GLOBAL QUERY FILTERS ON ALL 6 TABLES
        // Automatically applied to every query unless explicitly bypassed by system
        // =========================================================================

        modelBuilder.Entity<Merchant>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.BusinessName).HasMaxLength(150).IsRequired();
            b.Property(x => x.Email).HasMaxLength(200).IsRequired();
            b.Property(x => x.ApiKey).HasMaxLength(100).IsRequired();
            b.HasIndex(x => x.ApiKey).IsUnique();
            b.Property(x => x.PlatformFeePercentage).HasPrecision(8, 4);
            b.Property(x => x.FixedFeeAmount).HasPrecision(18, 4);
            b.HasQueryFilter(m => IsPlatformAdmin || m.Id == CurrentMerchantId);
        });

        modelBuilder.Entity<Account>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.AccountNumber).HasMaxLength(64).IsRequired();
            b.HasIndex(x => x.AccountNumber).IsUnique();
            b.HasIndex(x => new { x.MerchantId, x.Role, x.Currency });
            b.Property(x => x.Name).HasMaxLength(150).IsRequired();
            b.Property(x => x.Currency).HasMaxLength(3).IsRequired();
            b.Property(x => x.CurrentBalance).HasPrecision(18, 4);
            b.HasQueryFilter(a => IsPlatformAdmin || a.MerchantId == CurrentMerchantId);
        });

        modelBuilder.Entity<LedgerTransaction>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.ReferenceNumber).HasMaxLength(100).IsRequired();
            b.Property(x => x.Description).HasMaxLength(400).IsRequired();
            b.HasIndex(x => x.PostedAtUtc);
            b.HasIndex(x => x.RelatedPaymentId);
            b.HasMany(x => x.Entries)
                .WithOne(e => e.LedgerTransaction)
                .HasForeignKey(e => e.LedgerTransactionId)
                .OnDelete(DeleteBehavior.Cascade);
            b.HasQueryFilter(tx =>
                IsPlatformAdmin ||
                tx.Entries.Any(e => e.Account != null && e.Account.MerchantId == CurrentMerchantId));
        });

        modelBuilder.Entity<LedgerEntry>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.Amount).HasPrecision(18, 4);
            b.Property(x => x.Currency).HasMaxLength(3).IsRequired();
            b.Property(x => x.Description).HasMaxLength(400).IsRequired();
            b.HasIndex(x => new { x.LedgerTransactionId, x.Type });
            b.HasIndex(x => x.AccountId);
            b.HasOne(x => x.Account)
                .WithMany()
                .HasForeignKey(x => x.AccountId)
                .OnDelete(DeleteBehavior.Restrict);
            b.HasQueryFilter(e =>
                IsPlatformAdmin ||
                (e.Account != null && e.Account.MerchantId == CurrentMerchantId));
        });

        modelBuilder.Entity<Payment>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.Amount).HasPrecision(18, 4);
            b.Property(x => x.FeeAmount).HasPrecision(18, 4);
            b.Property(x => x.NetAmount).HasPrecision(18, 4);
            b.Property(x => x.Currency).HasMaxLength(3).IsRequired();
            b.Property(x => x.IdempotencyKey).HasMaxLength(128).IsRequired();
            b.HasIndex(x => x.IdempotencyKey).IsUnique();
            b.HasIndex(x => new { x.MerchantId, x.CreatedAtUtc });
            b.HasIndex(x => new { x.MerchantId, x.Status, x.CreatedAtUtc });
            b.HasIndex(x => x.ExternalReference);
            b.HasOne(x => x.Merchant)
                .WithMany()
                .HasForeignKey(x => x.MerchantId)
                .OnDelete(DeleteBehavior.Restrict);
            b.HasQueryFilter(p => IsPlatformAdmin || p.MerchantId == CurrentMerchantId);
        });

        modelBuilder.Entity<IdempotencyRecord>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.Key).HasMaxLength(128).IsRequired();
            b.HasIndex(x => x.Key).IsUnique();
            b.HasIndex(x => new { x.MerchantId, x.ExpiresAtUtc });
            b.HasQueryFilter(r => IsPlatformAdmin || r.MerchantId == CurrentMerchantId);
        });
    }
}
