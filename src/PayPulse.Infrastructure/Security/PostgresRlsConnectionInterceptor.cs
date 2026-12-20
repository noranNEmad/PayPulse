using System.Data.Common;
using PayPulse.Application.Common.Interfaces;

namespace PayPulse.Infrastructure.Security;

/// <summary>
/// Binds PostgreSQL session-level RLS context variables (app.current_merchant_id, app.is_platform_admin)
/// onto any opened Npgsql/ADO.NET DbConnection so native PostgreSQL Row-Level Security policies
/// in sql/001_enable_rls.sql enforce tenant isolation at the database engine level.
/// </summary>
public static class PostgresRlsSessionBinder
{
    public static async Task ApplyRlsSessionContextAsync(
        DbConnection connection,
        ITenantContext tenantContext,
        CancellationToken cancellationToken = default)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT
                set_config('app.current_merchant_id', @merchantId, false),
                set_config('app.is_platform_admin', @isAdmin, false);
            """;

        var merchantParam = cmd.CreateParameter();
        merchantParam.ParameterName = "merchantId";
        merchantParam.Value = tenantContext.MerchantId?.ToString() ?? string.Empty;
        cmd.Parameters.Add(merchantParam);

        var adminParam = cmd.CreateParameter();
        adminParam.ParameterName = "isAdmin";
        adminParam.Value = tenantContext.IsPlatformAdmin ? "true" : "false";
        cmd.Parameters.Add(adminParam);

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }
}
