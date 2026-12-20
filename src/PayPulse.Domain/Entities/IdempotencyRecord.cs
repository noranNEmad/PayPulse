using PayPulse.Domain.Common;

namespace PayPulse.Domain.Entities;

public class IdempotencyRecord : BaseEntity
{
    public string Key { get; private set; } = default!;
    public Guid? MerchantId { get; private set; }
    public string RequestPath { get; private set; } = default!;
    public string HttpMethod { get; private set; } = default!;
    public string RequestPayloadHash { get; private set; } = default!;
    public int? ResponseStatusCode { get; private set; }
    public string? ResponseBody { get; private set; }
    public bool IsCompleted { get; private set; }
    public DateTime ExpiresAtUtc { get; private set; }

    private IdempotencyRecord() { }

    public static IdempotencyRecord Create(
        string key,
        string requestPath,
        string httpMethod,
        string payloadHash,
        TimeSpan ttl,
        Guid? merchantId = null)
    {
        return new IdempotencyRecord
        {
            Key = key,
            MerchantId = merchantId,
            RequestPath = requestPath,
            HttpMethod = httpMethod,
            RequestPayloadHash = payloadHash,
            IsCompleted = false,
            ExpiresAtUtc = DateTime.UtcNow.Add(ttl)
        };
    }

    public void Complete(int statusCode, string responseBody)
    {
        ResponseStatusCode = statusCode;
        ResponseBody = responseBody;
        IsCompleted = true;
        UpdatedAtUtc = DateTime.UtcNow;
    }
}
