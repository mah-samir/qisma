using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Qisma.Api.Infrastructure;

/// <summary>
/// Applies migrations at startup. Free Postgres hosts (Neon) pause when idle and take a few seconds to wake,
/// so connection failures are retried for about a minute before giving up.
/// </summary>
public static class DatabaseInitializer
{
    public static async Task MigrateAsync(IServiceProvider services, ILogger logger, CancellationToken cancellationToken = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QismaDbContext>();
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await db.Database.MigrateAsync(cancellationToken);
                return;
            }
            catch (Exception ex) when (attempt < 12 && ex is NpgsqlException or TimeoutException)
            {
                logger.LogWarning(ex, "Database not reachable yet (attempt {Attempt}); retrying in 5 seconds", attempt);
                await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            }
        }
    }
}
