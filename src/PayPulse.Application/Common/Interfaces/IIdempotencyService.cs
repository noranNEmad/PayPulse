namespace PayPulse.Application.Common.Interfaces;

public sealed record IdempotentResponse(int StatusCode, string Body, string ContentType = "application/json");

public interface IIdempotencyService
{
    Task<IdempotentResponse?> GetAsync(string key, CancellationToken cancellationToken = default);
    Task<bool> TryAcquireLockAsync(string key, TimeSpan lockDuration, CancellationToken cancellationToken = default);
    Task SetAsync(string key, IdempotentResponse response, TimeSpan ttl, CancellationToken cancellationToken = default);
    Task ReleaseLockAsync(string key, CancellationToken cancellationToken = default);
}
