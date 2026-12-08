using LedgerFlow.Modules.Identity.Application;

namespace LedgerFlow.Api.Persistence;

/// <summary>
/// Initializes the database schema and idempotently seeds baseline company, users,
/// chart of accounts, approval rules, and sample financial operations during host startup.
/// </summary>
public sealed class DatabaseInitializerHostedService(
    IServiceScopeFactory scopeFactory,
    ILogger<DatabaseInitializerHostedService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LedgerFlowDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();

        await db.Database.EnsureCreatedAsync(cancellationToken);
        await LedgerFlowSeeder.SeedAsync(db, hasher, cancellationToken);
        logger.LogInformation("LedgerFlow database schema initialized and seed verified.");
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
