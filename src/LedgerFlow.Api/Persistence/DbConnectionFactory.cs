using System.Data;
using LedgerFlow.Shared.Contracts;
using Microsoft.Data.Sqlite;
using Npgsql;

namespace LedgerFlow.Api.Persistence;

public sealed class DbConnectionFactory(string provider, string connectionString) : IDbConnectionFactory
{
    public bool IsPostgreSql { get; } = string.Equals(provider, "PostgreSql", StringComparison.OrdinalIgnoreCase);

    public async Task<IDbConnection> OpenConnectionAsync(CancellationToken ct = default)
    {
        if (IsPostgreSql)
        {
            var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync(ct);
            return conn;
        }
        else
        {
            var conn = new SqliteConnection(connectionString);
            await conn.OpenAsync(ct);
            return conn;
        }
    }
}
