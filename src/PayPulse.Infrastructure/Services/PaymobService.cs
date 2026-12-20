using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PayPulse.Application.Common.Interfaces;
using PayPulse.Domain.Exceptions;

namespace PayPulse.Infrastructure.Services;

/// <summary>
/// Full Paymob Accept Integration (Intention API v1 + Unified Checkout + Official 20-Field HMAC-SHA512 Verification).
/// Automatically switches to Live/Test Paymob API when Paymob:SecretKey and Paymob:PublicKey are configured,
/// or runs in Paymob Sandbox Simulator mode locally for zero-config testing.
/// </summary>
public sealed class PaymobService(
    HttpClient httpClient,
    IConfiguration configuration,
    ILogger<PaymobService> logger) : IPaymobService
{
    private const string DefaultDevHmacSecret = "paypulse_dev_hmac_secret_replace_with_paymob_dashboard_hmac";

    private string BaseUrl => (configuration["Paymob:BaseUrl"] ?? "https://accept.paymob.com").TrimEnd('/');
    private string SecretKey => configuration["Paymob:SecretKey"] ?? string.Empty;
    private string PublicKey => configuration["Paymob:PublicKey"] ?? string.Empty;

    private bool IsLiveConfigured =>
        !string.IsNullOrWhiteSpace(SecretKey) &&
        !string.IsNullOrWhiteSpace(PublicKey);

    private string GetHmacSecretOrThrow()
    {
        var configured = configuration["Paymob:HmacSecret"];
        if (!string.IsNullOrWhiteSpace(configured))
            return configured;

        // Fail closed whenever live Paymob keys are configured — never fall back to a known dev secret
        if (IsLiveConfigured)
            throw new FintechDomainException("Security error: Paymob:HmacSecret must be configured when live Paymob keys are active.");

        return DefaultDevHmacSecret;
    }

    public PaymobConfigStatus GetStatus() => new(
        IsLiveConfigured: IsLiveConfigured,
        Mode: IsLiveConfigured ? "PaymobIntentionAPI" : "PaymobSandboxSimulator",
        BaseUrl: BaseUrl,
        WebhookEndpoint: "/api/webhooks/paymob",
        SupportedCurrencies: ["EGP", "USD", "SAR", "AED"]);

    public async Task<PaymobIntentionResult> CreateIntentionAsync(
        PaymobIntentionRequest request,
        CancellationToken cancellationToken = default)
    {
        var amountCents = (long)Math.Round(request.Amount * 100m, MidpointRounding.AwayFromZero);

        if (!IsLiveConfigured)
        {
            await Task.Delay(70, cancellationToken);
            var simIntentionId = $"pi_paymob_sim_{Guid.NewGuid():N}"[..26];
            var simSecret = $"egy_csk_sim_{Guid.NewGuid():N}";
            var simUrl = $"{BaseUrl}/unifiedcheckout/?publicKey=egy_pk_sandbox_demo&clientSecret={simSecret}";
            return new PaymobIntentionResult(simIntentionId, simSecret, simUrl, "PaymobSandboxSimulator");
        }

        var integrationIdRaw = request.UseMobileWallet
            ? configuration["Paymob:WalletIntegrationId"]
            : configuration["Paymob:CardIntegrationId"];

        if (!int.TryParse(integrationIdRaw, out var integrationId) || integrationId <= 0)
        {
            throw new FintechDomainException(
                request.UseMobileWallet
                    ? "Paymob:WalletIntegrationId is missing or invalid in appsettings.json."
                    : "Paymob:CardIntegrationId is missing or invalid in appsettings.json.");
        }

        var notificationUrl = configuration["Paymob:NotificationUrl"];
        var redirectionUrl = configuration["Paymob:RedirectionUrl"] ?? "http://localhost:5173/?paymob_return=true";

        var body = new Dictionary<string, object?>
        {
            ["amount"] = amountCents,
            ["currency"] = request.Currency.ToUpperInvariant(),
            ["payment_methods"] = new[] { integrationId },
            ["items"] = new[]
            {
                new
                {
                    name = request.Description ?? "PayPulse Payment",
                    amount = amountCents,
                    description = request.Description ?? "PayPulse Fintech Checkout",
                    quantity = 1
                }
            },
            ["billing_data"] = new
            {
                apartment = "NA",
                first_name = request.FirstName,
                last_name = request.LastName,
                street = "NA",
                building = "NA",
                phone_number = request.PhoneNumber,
                country = "EGY",
                email = request.CustomerEmail,
                floor = "NA",
                state = "Cairo"
            },
            ["special_reference"] = request.PaymentId.ToString(),
            ["redirection_url"] = redirectionUrl
        };

        if (!string.IsNullOrWhiteSpace(notificationUrl))
            body["notification_url"] = notificationUrl;

        using var httpReq = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/v1/intention/")
        {
            Content = JsonContent.Create(body)
        };
        httpReq.Headers.Authorization = new AuthenticationHeaderValue("Token", SecretKey);

        using var response = await httpClient.SendAsync(httpReq, cancellationToken);
        var rawJson = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            logger.LogError("Paymob Intention API failed ({Status}): {Body}", response.StatusCode, rawJson);
            throw new FintechDomainException($"Paymob Intention API returned {(int)response.StatusCode}: {rawJson}");
        }

        using var doc = JsonDocument.Parse(rawJson);
        var root = doc.RootElement;
        var intentionId = root.TryGetProperty("id", out var idProp) ? idProp.GetString() ?? string.Empty : string.Empty;
        var clientSecret = root.TryGetProperty("client_secret", out var csProp) ? csProp.GetString() ?? string.Empty : string.Empty;

        if (string.IsNullOrWhiteSpace(clientSecret))
            throw new FintechDomainException("Paymob Intention API did not return a valid client_secret.");

        var checkoutUrl = $"{BaseUrl}/unifiedcheckout/?publicKey={Uri.EscapeDataString(PublicKey)}&clientSecret={Uri.EscapeDataString(clientSecret)}";

        return new PaymobIntentionResult(intentionId, clientSecret, checkoutUrl, "PaymobIntentionAPI");
    }

    /// <summary>
    /// Computes the official Paymob Accept HMAC-SHA512 over the 20 documented transaction callback fields
    /// concatenated in strict alphabetical order.
    /// </summary>
    public string ComputeHmac(PaymobTransactionObj t)
    {
        static string Bool(bool v) => v ? "true" : "false";

        var concatenated = string.Concat(
            t.AmountCents.ToString(),
            t.CreatedAt ?? string.Empty,
            t.Currency ?? string.Empty,
            Bool(t.ErrorOccured),
            Bool(t.HasParentTransaction),
            t.Id.ToString(),
            t.IntegrationId.ToString(),
            Bool(t.Is3DSecure),
            Bool(t.IsAuth),
            Bool(t.IsCapture),
            Bool(t.IsRefunded),
            Bool(t.IsStandalonePayment),
            Bool(t.IsVoided),
            (t.Order?.Id ?? 0).ToString(),
            t.Owner.ToString(),
            Bool(t.Pending),
            t.SourceData?.Pan ?? string.Empty,
            t.SourceData?.SubType ?? string.Empty,
            t.SourceData?.Type ?? string.Empty,
            Bool(t.Success));

        var keyBytes = Encoding.UTF8.GetBytes(GetHmacSecretOrThrow());
        var dataBytes = Encoding.UTF8.GetBytes(concatenated);
        var hashBytes = HMACSHA512.HashData(keyBytes, dataBytes);

        return Convert.ToHexString(hashBytes).ToLowerInvariant();
    }

    public bool VerifyHmac(PaymobTransactionObj transaction, string receivedHmac)
    {
        if (string.IsNullOrWhiteSpace(receivedHmac))
            return false;

        var expected = ComputeHmac(transaction);
        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        var receivedBytes = Encoding.UTF8.GetBytes(receivedHmac.Trim().ToLowerInvariant());

        return expectedBytes.Length == receivedBytes.Length &&
               CryptographicOperations.FixedTimeEquals(expectedBytes, receivedBytes);
    }
}
