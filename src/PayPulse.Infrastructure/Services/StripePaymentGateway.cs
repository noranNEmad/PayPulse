using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PayPulse.Application.Common.Interfaces;
using Stripe;

namespace PayPulse.Infrastructure.Services;

public sealed class StripePaymentGateway(
    IConfiguration configuration,
    ILogger<StripePaymentGateway> logger) : IPaymentGateway
{
    public async Task<PaymentGatewayResult> ChargeAsync(
        PaymentGatewayRequest request,
        CancellationToken cancellationToken = default)
    {
        var secretKey = configuration["Stripe:SecretKey"];
        var isLiveStripeConfigured = !string.IsNullOrWhiteSpace(secretKey) && secretKey.StartsWith("sk_");

        if (isLiveStripeConfigured)
        {
            try
            {
                var client = new StripeClient(secretKey);
                var service = new PaymentIntentService(client);
                var options = new PaymentIntentCreateOptions
                {
                    Amount = (long)Math.Round(request.Amount * 100m, MidpointRounding.AwayFromZero),
                    Currency = request.Currency.ToLowerInvariant(),
                    ReceiptEmail = request.CustomerEmail,
                    Description = request.Description ?? "PayPulse Fintech Payment",
                    Confirm = true,
                    AutomaticPaymentMethods = new PaymentIntentAutomaticPaymentMethodsOptions
                    {
                        Enabled = true,
                        AllowRedirects = "never"
                    }
                };
                var reqOptions = new RequestOptions { IdempotencyKey = request.IdempotencyKey };
                var intent = await service.CreateAsync(options, reqOptions, cancellationToken);

                return new PaymentGatewayResult(
                    Succeeded: intent.Status == "succeeded",
                    ExternalReference: intent.Id,
                    FailureReason: intent.Status == "succeeded" ? null : $"Stripe status: {intent.Status}",
                    ProviderMode: "StripeLiveAPI");
            }
            catch (StripeException ex)
            {
                logger.LogWarning(ex, "Stripe charge failed for idempotency key {Key}", request.IdempotencyKey);
                return new PaymentGatewayResult(false, null, ex.StripeError?.Message ?? ex.Message, "StripeLiveAPI");
            }
        }

        // Realistic Fintech Sandbox Simulator (zero external config needed for local dev!)
        await Task.Delay(80, cancellationToken);

        var shouldDecline =
            request.CustomerEmail.Contains("decline", StringComparison.OrdinalIgnoreCase) ||
            request.CustomerEmail.Contains("fail", StringComparison.OrdinalIgnoreCase) ||
            request.Amount == 666m;

        if (shouldDecline)
        {
            return new PaymentGatewayResult(
                Succeeded: false,
                ExternalReference: null,
                FailureReason: "Insufficient funds or card declined by issuing bank (Simulated).",
                ProviderMode: "StripeSandboxSimulator");
        }

        return new PaymentGatewayResult(
            Succeeded: true,
            ExternalReference: $"pi_sim_{Guid.NewGuid():N}"[..24],
            FailureReason: null,
            ProviderMode: "StripeSandboxSimulator");
    }
}
