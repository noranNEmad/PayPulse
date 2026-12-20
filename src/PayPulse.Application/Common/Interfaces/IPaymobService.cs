using System.Text.Json.Serialization;

namespace PayPulse.Application.Common.Interfaces;

public sealed record PaymobConfigStatus(
    bool IsLiveConfigured,
    string Mode,
    string BaseUrl,
    string WebhookEndpoint,
    string[] SupportedCurrencies);

public sealed record PaymobIntentionRequest(
    Guid PaymentId,
    decimal Amount,
    string Currency,
    string CustomerEmail,
    string FirstName,
    string LastName,
    string PhoneNumber,
    string? Description,
    bool UseMobileWallet);

public sealed record PaymobIntentionResult(
    string IntentionId,
    string ClientSecret,
    string CheckoutUrl,
    string Mode);

public sealed class PaymobWebhookPayload
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = "TRANSACTION";

    [JsonPropertyName("obj")]
    public PaymobTransactionObj Obj { get; set; } = new();
}

public sealed class PaymobTransactionObj
{
    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("pending")]
    public bool Pending { get; set; }

    [JsonPropertyName("amount_cents")]
    public long AmountCents { get; set; }

    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("is_auth")]
    public bool IsAuth { get; set; }

    [JsonPropertyName("is_capture")]
    public bool IsCapture { get; set; }

    [JsonPropertyName("is_standalone_payment")]
    public bool IsStandalonePayment { get; set; } = true;

    [JsonPropertyName("is_voided")]
    public bool IsVoided { get; set; }

    [JsonPropertyName("is_refunded")]
    public bool IsRefunded { get; set; }

    [JsonPropertyName("is_3d_secure")]
    public bool Is3DSecure { get; set; } = true;

    [JsonPropertyName("integration_id")]
    public long IntegrationId { get; set; }

    [JsonPropertyName("has_parent_transaction")]
    public bool HasParentTransaction { get; set; }

    [JsonPropertyName("order")]
    public PaymobOrderObj Order { get; set; } = new();

    [JsonPropertyName("created_at")]
    public string CreatedAt { get; set; } = string.Empty;

    [JsonPropertyName("currency")]
    public string Currency { get; set; } = "EGP";

    [JsonPropertyName("error_occured")]
    public bool ErrorOccured { get; set; }

    [JsonPropertyName("owner")]
    public long Owner { get; set; }

    [JsonPropertyName("source_data")]
    public PaymobSourceDataObj SourceData { get; set; } = new();
}

public sealed class PaymobOrderObj
{
    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("merchant_order_id")]
    public string? MerchantOrderId { get; set; }
}

public sealed class PaymobSourceDataObj
{
    [JsonPropertyName("pan")]
    public string Pan { get; set; } = "2346";

    [JsonPropertyName("type")]
    public string Type { get; set; } = "card";

    [JsonPropertyName("sub_type")]
    public string SubType { get; set; } = "MasterCard";
}

public interface IPaymobService
{
    PaymobConfigStatus GetStatus();
    Task<PaymobIntentionResult> CreateIntentionAsync(PaymobIntentionRequest request, CancellationToken cancellationToken = default);
    string ComputeHmac(PaymobTransactionObj transaction);
    bool VerifyHmac(PaymobTransactionObj transaction, string receivedHmac);
}
