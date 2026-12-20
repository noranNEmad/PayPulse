using PayPulse.Domain.Common;
using PayPulse.Domain.Enums;
using PayPulse.Domain.Exceptions;

namespace PayPulse.Domain.Entities;

public class Account : BaseEntity, IAggregateRoot
{
    public string AccountNumber { get; private set; } = default!;
    public string Name { get; private set; } = default!;
    public string Currency { get; private set; } = "USD";
    public AccountType Type { get; private set; }
    public AccountRole Role { get; private set; }
    public Guid? MerchantId { get; private set; }
    public decimal CurrentBalance { get; private set; }
    public bool IsActive { get; private set; } = true;

    private Account() { }

    public static Account Create(
        string accountNumber,
        string name,
        string currency,
        AccountType type,
        AccountRole role,
        Guid? merchantId = null)
    {
        return new Account
        {
            AccountNumber = accountNumber,
            Name = name,
            Currency = currency.ToUpperInvariant(),
            Type = type,
            Role = role,
            MerchantId = merchantId,
            CurrentBalance = 0m,
            IsActive = true
        };
    }

    public void ApplyEntry(decimal amount, EntryType entryType)
    {
        if (amount <= 0)
            throw new FintechDomainException("Entry amount must be strictly greater than zero.");

        // Normal balance rules in accounting:
        // Assets & Expenses increase with Debit, decrease with Credit.
        // Liabilities, Equity & Revenue increase with Credit, decrease with Debit.
        bool increases = Type switch
        {
            AccountType.Asset or AccountType.Expense => entryType == EntryType.Debit,
            AccountType.Liability or AccountType.Equity or AccountType.Revenue => entryType == EntryType.Credit,
            _ => throw new ArgumentOutOfRangeException()
        };

        if (increases)
        {
            CurrentBalance += amount;
        }
        else
        {
            if (Type == AccountType.Liability && Role == AccountRole.MerchantAvailableBalance && CurrentBalance < amount)
            {
                throw new InsufficientFundsException(Id, amount, CurrentBalance);
            }
            CurrentBalance -= amount;
        }

        UpdatedAtUtc = DateTime.UtcNow;
    }
}
