using PayPulse.Domain.Common;
using PayPulse.Domain.Enums;

namespace PayPulse.Domain.Entities;

public class Merchant : BaseEntity, IAggregateRoot
{
    public string BusinessName { get; private set; } = default!;
    public string Email { get; private set; } = default!;
    public string ApiKey { get; private set; } = default!;
    public string DefaultCurrency { get; private set; } = "USD";
    public decimal PlatformFeePercentage { get; private set; } = 2.5m; // 2.5% standard fintech fee
    public decimal FixedFeeAmount { get; private set; } = 0.30m; // $0.30 standard fixed fee
    public bool IsActive { get; private set; } = true;
    public string? WebhookUrl { get; private set; }

    private Merchant() { }

    public static Merchant Create(string businessName, string email, string defaultCurrency = "USD")
    {
        return new Merchant
        {
            BusinessName = businessName,
            Email = email.ToLowerInvariant(),
            ApiKey = $"pk_live_{Guid.NewGuid():N}",
            DefaultCurrency = defaultCurrency.ToUpperInvariant(),
            PlatformFeePercentage = 2.5m,
            FixedFeeAmount = 0.30m,
            IsActive = true
        };
    }

    public (decimal feeAmount, decimal netAmount) CalculateFees(decimal amount)
    {
        decimal fee = Math.Round((amount * (PlatformFeePercentage / 100m)) + FixedFeeAmount, 2);
        decimal net = amount - fee;
        return (fee, net);
    }
}
