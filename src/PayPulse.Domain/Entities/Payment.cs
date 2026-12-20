using PayPulse.Domain.Common;
using PayPulse.Domain.Enums;

namespace PayPulse.Domain.Entities;

public class Payment : BaseEntity, IAggregateRoot
{
    public Guid MerchantId { get; private set; }
    public decimal Amount { get; private set; }
    public string Currency { get; private set; } = "USD";
    public decimal FeeAmount { get; private set; }
    public decimal NetAmount { get; private set; }
    public TransactionStatus Status { get; private set; } = TransactionStatus.Pending;
    public PaymentMethodType Method { get; private set; }
    public string CustomerEmail { get; private set; } = default!;
    public string? CustomerName { get; private set; }
    public string? Description { get; private set; }
    public string IdempotencyKey { get; private set; } = default!;
    public string? ExternalReference { get; private set; } // e.g., Stripe PaymentIntent or Checkout Session ID
    public string? FailureReason { get; private set; }

    public Merchant? Merchant { get; private set; }

    private Payment() { }

    public static Payment Create(
        Guid merchantId,
        decimal amount,
        string currency,
        decimal feeAmount,
        decimal netAmount,
        string idempotencyKey,
        string customerEmail,
        PaymentMethodType method = PaymentMethodType.CreditCard,
        string? customerName = null,
        string? description = null)
    {
        return new Payment
        {
            MerchantId = merchantId,
            Amount = amount,
            Currency = currency.ToUpperInvariant(),
            FeeAmount = feeAmount,
            NetAmount = netAmount,
            IdempotencyKey = idempotencyKey,
            CustomerEmail = customerEmail,
            Method = method,
            CustomerName = customerName,
            Description = description,
            Status = TransactionStatus.Pending
        };
    }

    public void AttachExternalReference(string externalReference)
    {
        ExternalReference = externalReference;
        UpdatedAtUtc = DateTime.UtcNow;
    }

    public void MarkSucceeded(string externalReference)
    {
        Status = TransactionStatus.Succeeded;
        ExternalReference = externalReference;
        UpdatedAtUtc = DateTime.UtcNow;
    }

    public void MarkFailed(string reason)
    {
        Status = TransactionStatus.Failed;
        FailureReason = reason;
        UpdatedAtUtc = DateTime.UtcNow;
    }

    public void MarkRefunded()
    {
        if (Status != TransactionStatus.Succeeded)
            throw new Exceptions.FintechDomainException("Only succeeded payments can be refunded.");

        Status = TransactionStatus.Refunded;
        UpdatedAtUtc = DateTime.UtcNow;
    }
}
