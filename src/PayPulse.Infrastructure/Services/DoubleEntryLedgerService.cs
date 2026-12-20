using Microsoft.EntityFrameworkCore;
using PayPulse.Application.Common.Interfaces;
using PayPulse.Domain.Entities;
using PayPulse.Domain.Enums;
using PayPulse.Infrastructure.Persistence;

namespace PayPulse.Infrastructure.Services;

public sealed class DoubleEntryLedgerService(PayPulseDbContext db) : ILedgerService
{
    public async Task EnsurePlatformAccountsAsync(string currency, CancellationToken cancellationToken = default)
    {
        var cur = currency.ToUpperInvariant();
        var bankNumber = $"1000-BANK-{cur}";
        var feeNumber = $"4000-FEES-{cur}";

        if (!await db.AccountsSet.IgnoreQueryFilters().AnyAsync(a => a.AccountNumber == bankNumber, cancellationToken))
        {
            db.AccountsSet.Add(Account.Create(
                bankNumber,
                $"PayPulse Bank Clearing ({cur})",
                cur,
                AccountType.Asset,
                AccountRole.BankClearing));
        }

        if (!await db.AccountsSet.IgnoreQueryFilters().AnyAsync(a => a.AccountNumber == feeNumber, cancellationToken))
        {
            db.AccountsSet.Add(Account.Create(
                feeNumber,
                $"PayPulse Platform Fee Revenue ({cur})",
                cur,
                AccountType.Revenue,
                AccountRole.PlatformFeeRevenue));
        }

        await db.SaveChangesAsSystemAsync(cancellationToken);
    }

    public async Task<(Account Available, Account Pending)> EnsureMerchantAccountsAsync(
        Merchant merchant,
        string? currency = null,
        CancellationToken cancellationToken = default)
    {
        var cur = (currency ?? merchant.DefaultCurrency).ToUpperInvariant();
        var shortId = merchant.Id.ToString("N")[..6].ToUpperInvariant();
        var availNum = $"2000-AVAIL-{shortId}-{cur}";
        var pendNum = $"2100-PEND-{shortId}-{cur}";

        var avail = await db.AccountsSet.IgnoreQueryFilters().FirstOrDefaultAsync(
            a => a.MerchantId == merchant.Id && a.Role == AccountRole.MerchantAvailableBalance && a.Currency == cur,
            cancellationToken);

        if (avail is null)
        {
            avail = Account.Create(
                availNum,
                $"{merchant.BusinessName} — Available Balance ({cur})",
                cur,
                AccountType.Liability,
                AccountRole.MerchantAvailableBalance,
                merchant.Id);
            db.AccountsSet.Add(avail);
        }

        var pending = await db.AccountsSet.IgnoreQueryFilters().FirstOrDefaultAsync(
            a => a.MerchantId == merchant.Id && a.Role == AccountRole.MerchantPendingSettlement && a.Currency == cur,
            cancellationToken);

        if (pending is null)
        {
            pending = Account.Create(
                pendNum,
                $"{merchant.BusinessName} — Pending Settlement ({cur})",
                cur,
                AccountType.Liability,
                AccountRole.MerchantPendingSettlement,
                merchant.Id);
            db.AccountsSet.Add(pending);
        }

        await db.SaveChangesAsSystemAsync(cancellationToken);
        return (avail, pending);
    }

    public async Task<LedgerTransaction> PostPaymentSuccessAsync(
        Payment payment,
        Merchant merchant,
        CancellationToken cancellationToken = default)
    {
        var cur = payment.Currency.ToUpperInvariant();
        await EnsurePlatformAccountsAsync(cur, cancellationToken);
        var (merchantAvail, _) = await EnsureMerchantAccountsAsync(merchant, cur, cancellationToken);

        var bankAccount = await db.AccountsSet.IgnoreQueryFilters().FirstAsync(
            a => a.Role == AccountRole.BankClearing && a.Currency == cur,
            cancellationToken);

        var feeAccount = await db.AccountsSet.IgnoreQueryFilters().FirstAsync(
            a => a.Role == AccountRole.PlatformFeeRevenue && a.Currency == cur,
            cancellationToken);

        var tx = LedgerTransaction.Create(
            $"JRN-PAY-{payment.Id.ToString("N")[..8].ToUpperInvariant()}",
            $"Payment settled for {merchant.BusinessName} ({payment.CustomerEmail})",
            payment.Id);

        tx.AddDebit(bankAccount.Id, payment.Amount, cur, $"Customer funds received ({payment.Method})")
          .AddCredit(merchantAvail.Id, payment.NetAmount, cur, $"Net settlement credited to {merchant.BusinessName}");

        if (payment.FeeAmount > 0)
        {
            tx.AddCredit(feeAccount.Id, payment.FeeAmount, cur, $"PayPulse processing fee ({merchant.PlatformFeePercentage}% + {merchant.FixedFeeAmount:F2})");
        }

        tx.ValidateBalance();

        bankAccount.ApplyEntry(payment.Amount, EntryType.Debit);
        merchantAvail.ApplyEntry(payment.NetAmount, EntryType.Credit);
        if (payment.FeeAmount > 0)
            feeAccount.ApplyEntry(payment.FeeAmount, EntryType.Credit);

        db.LedgerTransactionsSet.Add(tx);
        await db.SaveChangesAsSystemAsync(cancellationToken);

        return tx;
    }

    public async Task<LedgerTransaction> PostRefundAsync(
        Payment payment,
        Merchant merchant,
        CancellationToken cancellationToken = default)
    {
        var cur = payment.Currency.ToUpperInvariant();
        await EnsurePlatformAccountsAsync(cur, cancellationToken);
        var (merchantAvail, _) = await EnsureMerchantAccountsAsync(merchant, cur, cancellationToken);

        var bankAccount = await db.AccountsSet.IgnoreQueryFilters().FirstAsync(
            a => a.Role == AccountRole.BankClearing && a.Currency == cur,
            cancellationToken);

        var feeAccount = await db.AccountsSet.IgnoreQueryFilters().FirstAsync(
            a => a.Role == AccountRole.PlatformFeeRevenue && a.Currency == cur,
            cancellationToken);

        var tx = LedgerTransaction.Create(
            $"JRN-REF-{payment.Id.ToString("N")[..8].ToUpperInvariant()}",
            $"Refund issued for {merchant.BusinessName} ({payment.CustomerEmail})",
            payment.Id);

        tx.AddDebit(merchantAvail.Id, payment.NetAmount, cur, $"Net settlement reversed from {merchant.BusinessName}");
        if (payment.FeeAmount > 0)
            tx.AddDebit(feeAccount.Id, payment.FeeAmount, cur, "Platform fee reversed on refund");

        tx.AddCredit(bankAccount.Id, payment.Amount, cur, $"Refund disbursed back to {payment.CustomerEmail}");

        tx.ValidateBalance();

        merchantAvail.ApplyEntry(payment.NetAmount, EntryType.Debit);
        if (payment.FeeAmount > 0)
            feeAccount.ApplyEntry(payment.FeeAmount, EntryType.Debit);
        bankAccount.ApplyEntry(payment.Amount, EntryType.Credit);

        db.LedgerTransactionsSet.Add(tx);
        await db.SaveChangesAsSystemAsync(cancellationToken);

        return tx;
    }

    public async Task<LedgerIntegrityReport> VerifyIntegrityAsync(CancellationToken cancellationToken = default)
    {
        // O(1) memory DB-side aggregation instead of loading all ledger rows into RAM
        var allEntries = db.LedgerEntriesSet.IgnoreQueryFilters().AsNoTracking();
        var txCount = await db.LedgerTransactionsSet.IgnoreQueryFilters().CountAsync(cancellationToken);
        var entryCount = await allEntries.CountAsync(cancellationToken);

        var totalDebits = await allEntries
            .Where(e => e.Type == EntryType.Debit)
            .Select(e => e.Amount)
            .SumAsync(cancellationToken);

        var totalCredits = await allEntries
            .Where(e => e.Type == EntryType.Credit)
            .Select(e => e.Amount)
            .SumAsync(cancellationToken);

        var diff = Math.Abs(totalDebits - totalCredits);

        return new LedgerIntegrityReport(
            IsBalanced: diff <= 0.0001m,
            TotalDebits: totalDebits,
            TotalCredits: totalCredits,
            Discrepancy: diff,
            TransactionCount: txCount,
            EntryCount: entryCount);
    }
}
