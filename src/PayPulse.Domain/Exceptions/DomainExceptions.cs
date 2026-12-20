namespace PayPulse.Domain.Exceptions;

public class FintechDomainException : Exception
{
    public FintechDomainException(string message) : base(message) { }
}

public class UnbalancedLedgerException : FintechDomainException
{
    public UnbalancedLedgerException(decimal debits, decimal credits)
        : base($"Double-entry ledger transaction is unbalanced! Total Debits: {debits:F4}, Total Credits: {credits:F4}. Must balance to zero difference.")
    {
    }
}

public class InsufficientFundsException : FintechDomainException
{
    public InsufficientFundsException(Guid accountId, decimal requested, decimal available)
        : base($"Account {accountId} has insufficient funds. Requested: {requested:F4}, Available: {available:F4}.")
    {
    }
}

public class DuplicateIdempotentRequestException : FintechDomainException
{
    public DuplicateIdempotentRequestException(string key)
        : base($"An operation with Idempotency Key '{key}' is currently being processed or has already completed.")
    {
    }
}

public class RowLevelSecurityViolationException : FintechDomainException
{
    public RowLevelSecurityViolationException(string message)
        : base(message)
    {
    }
}
