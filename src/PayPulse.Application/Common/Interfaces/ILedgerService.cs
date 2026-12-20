using PayPulse.Domain.Entities;

namespace PayPulse.Application.Common.Interfaces;

public sealed record LedgerIntegrityReport(
    bool IsBalanced,
    decimal TotalDebits,
    decimal TotalCredits,
    decimal Discrepancy,
    int TransactionCount,
    int EntryCount);

public interface ILedgerService
{
    Task EnsurePlatformAccountsAsync(string currency, CancellationToken cancellationToken = default);
    Task<(Account Available, Account Pending)> EnsureMerchantAccountsAsync(Merchant merchant, string? currency = null, CancellationToken cancellationToken = default);
    Task<LedgerTransaction> PostPaymentSuccessAsync(Payment payment, Merchant merchant, CancellationToken cancellationToken = default);
    Task<LedgerTransaction> PostRefundAsync(Payment payment, Merchant merchant, CancellationToken cancellationToken = default);
    Task<LedgerIntegrityReport> VerifyIntegrityAsync(CancellationToken cancellationToken = default);
}
