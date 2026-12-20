namespace PayPulse.Domain.Enums;

public enum AccountType
{
    Asset = 1,
    Liability = 2,
    Equity = 3,
    Revenue = 4,
    Expense = 5
}

public enum AccountRole
{
    MerchantAvailableBalance = 1,
    MerchantPendingSettlement = 2,
    PlatformFeeRevenue = 3,
    CustomerEscrow = 4,
    BankClearing = 5
}

public enum EntryType
{
    Debit = 1,
    Credit = 2
}

public enum TransactionStatus
{
    Pending = 1,
    Processing = 2,
    Succeeded = 3,
    Failed = 4,
    Refunded = 5
}

public enum PaymentMethodType
{
    CreditCard = 1,
    StripeCheckout = 2,
    BankTransfer = 3,
    DigitalWallet = 4,
    PaymobCard = 5,
    PaymobWallet = 6
}
