namespace PayPulse.Application.Common.Interfaces;

public interface ITenantContext
{
    Guid? MerchantId { get; }
    string? MerchantName { get; }
    bool IsPlatformAdmin { get; }
    string ScopeMode { get; }
    void SetMerchant(Guid merchantId, string merchantName);
    void SetPlatformAdmin();
}

public sealed record RlsTablePolicyDto(
    string TableName,
    bool RlsEnabled,
    bool ForceRls,
    bool AppendOnlyImmutable,
    string IsolationRule,
    string EnforcementLayers);

public sealed record RlsStatusDto(
    bool IsActive,
    string CurrentScope,
    Guid? CurrentMerchantId,
    string? CurrentMerchantName,
    string DatabaseProvider,
    string SqlScriptPath,
    List<RlsTablePolicyDto> Policies);
