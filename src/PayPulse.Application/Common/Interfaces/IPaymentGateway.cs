namespace PayPulse.Application.Common.Interfaces;

public sealed record PaymentGatewayRequest(
    decimal Amount,
    string Currency,
    string CustomerEmail,
    string? Description,
    string IdempotencyKey);

public sealed record PaymentGatewayResult(
    bool Succeeded,
    string? ExternalReference,
    string? FailureReason,
    string ProviderMode);

public interface IPaymentGateway
{
    Task<PaymentGatewayResult> ChargeAsync(PaymentGatewayRequest request, CancellationToken cancellationToken = default);
}
