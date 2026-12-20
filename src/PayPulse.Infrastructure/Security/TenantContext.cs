using PayPulse.Application.Common.Interfaces;

namespace PayPulse.Infrastructure.Security;

public sealed class TenantContext : ITenantContext
{
    public Guid? MerchantId { get; private set; }
    public string? MerchantName { get; private set; }
    public bool IsPlatformAdmin { get; private set; } = true;
    public string ScopeMode => IsPlatformAdmin ? "PlatformAdmin" : "MerchantTenant";

    public void SetMerchant(Guid merchantId, string merchantName)
    {
        MerchantId = merchantId;
        MerchantName = merchantName;
        IsPlatformAdmin = false;
    }

    public void SetPlatformAdmin()
    {
        MerchantId = null;
        MerchantName = null;
        IsPlatformAdmin = true;
    }
}
