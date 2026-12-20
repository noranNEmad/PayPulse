using PayPulse.Domain.Common;
using PayPulse.Domain.Enums;
using PayPulse.Domain.Exceptions;

namespace PayPulse.Domain.Entities;

public class LedgerTransaction : BaseEntity, IAggregateRoot
{
    public string ReferenceNumber { get; private set; } = default!;
    public string Description { get; private set; } = default!;
    public DateTime PostedAtUtc { get; private set; } = DateTime.UtcNow;
    public Guid? RelatedPaymentId { get; private set; }

    private readonly List<LedgerEntry> _entries = [];
    public IReadOnlyCollection<LedgerEntry> Entries => _entries.AsReadOnly();

    private LedgerTransaction() { }

    public static LedgerTransaction Create(string referenceNumber, string description, Guid? relatedPaymentId = null)
    {
        return new LedgerTransaction
        {
            ReferenceNumber = referenceNumber,
            Description = description,
            PostedAtUtc = DateTime.UtcNow,
            RelatedPaymentId = relatedPaymentId
        };
    }

    public LedgerTransaction AddDebit(Guid accountId, decimal amount, string currency, string description)
    {
        return AddEntry(accountId, amount, currency, EntryType.Debit, description);
    }

    public LedgerTransaction AddCredit(Guid accountId, decimal amount, string currency, string description)
    {
        return AddEntry(accountId, amount, currency, EntryType.Credit, description);
    }

    private LedgerTransaction AddEntry(Guid accountId, decimal amount, string currency, EntryType type, string description)
    {
        if (amount <= 0)
            throw new FintechDomainException("Ledger entry amount must be positive.");

        _entries.Add(new LedgerEntry(Id, accountId, amount, currency.ToUpperInvariant(), type, description));
        return this;
    }

    public void ValidateBalance()
    {
        if (_entries.Count < 2)
            throw new FintechDomainException("A double-entry transaction must contain at least two entries (one debit, one credit).");

        decimal totalDebits = _entries.Where(e => e.Type == EntryType.Debit).Sum(e => e.Amount);
        decimal totalCredits = _entries.Where(e => e.Type == EntryType.Credit).Sum(e => e.Amount);

        // Allow tiny delta tolerance for floating point representations, though decimal is exact.
        if (Math.Abs(totalDebits - totalCredits) > 0.0001m)
        {
            throw new UnbalancedLedgerException(totalDebits, totalCredits);
        }
    }
}

public class LedgerEntry : BaseEntity
{
    public Guid LedgerTransactionId { get; private set; }
    public Guid AccountId { get; private set; }
    public decimal Amount { get; private set; }
    public string Currency { get; private set; } = "USD";
    public EntryType Type { get; private set; }
    public string Description { get; private set; } = default!;

    public LedgerTransaction? LedgerTransaction { get; private set; }
    public Account? Account { get; private set; }

    private LedgerEntry() { }

    internal LedgerEntry(Guid transactionId, Guid accountId, decimal amount, string currency, EntryType type, string description)
    {
        LedgerTransactionId = transactionId;
        AccountId = accountId;
        Amount = amount;
        Currency = currency;
        Type = type;
        Description = description;
    }
}
