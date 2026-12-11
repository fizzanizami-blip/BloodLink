using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BloodLink.Infrastructure.Persistence;

public sealed class SqlServerReadinessCheck(
    BloodLinkDbContext dbContext,
    ILogger<SqlServerReadinessCheck> logger)
{
    public async Task<bool> IsReadyAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(dbContext.Database.GetConnectionString()))
        {
            logger.LogWarning("SQL Server readiness check has no configured connection string.");
            return false;
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));

        try
        {
            await dbContext.Database.OpenConnectionAsync(deadline.Token);
            await dbContext.Database.CloseConnectionAsync();
            return true;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("SQL Server readiness check timed out.");
            return false;
        }
        catch (SqlException exception)
        {
            logger.LogWarning("SQL Server readiness check failed with SQL error {SqlErrorNumber}.", exception.Number);
            return false;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            logger.LogWarning("SQL Server readiness check failed with {ErrorType}.", exception.GetType().Name);
            return false;
        }
    }
}
