using AdoptionsService.Infrastructure.Abstractions;
using Dapper;

namespace AdoptionsService.Infrastructure.Migrations;

public static class CatalogSyncMigration
{
    public static async Task ApplyAsync(IUnitOfWork uow, IDbSession session, CancellationToken ct)
    {
        using var stream = typeof(CatalogSyncMigration).Assembly.GetManifestResourceStream("Migrations.008_CatalogSync.sql")
            ?? throw new InvalidOperationException("The catalog sync migration is missing.");
        using var reader = new StreamReader(stream);
        var migration = await reader.ReadToEndAsync(ct);

        await uow.ExecuteInTransactionAsync(async () =>
        {
            var connection = await session.GetOpenConnectionAsync(ct);
            return await connection.ExecuteAsync(new CommandDefinition(migration, transaction: session.Transaction,
                cancellationToken: ct));
        }, ct: ct);
    }
}
