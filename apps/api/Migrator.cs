using System.Reflection;
using Npgsql;

namespace StoneFree;

internal static class Migrator
{
    public static async Task Run(string connectionString)
    {
        await using var database = new NpgsqlConnection(connectionString);
        await database.OpenAsync();
        await using var transaction = await database.BeginTransactionAsync();
        await using var command = database.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select pg_advisory_xact_lock(7121023);
            create schema if not exists stone_free;
            create table if not exists stone_free.schema_migrations (name text primary key);
            """;
        await command.ExecuteNonQueryAsync();

        var assembly = Assembly.GetExecutingAssembly();
        foreach (var name in assembly.GetManifestResourceNames().Where(name => name.EndsWith(".sql")).Order())
        {
            command.CommandText = "select exists (select 1 from stone_free.schema_migrations where name = $1)";
            command.Parameters.Clear();
            command.Parameters.Add(new NpgsqlParameter { Value = name });
            if (await command.ExecuteScalarAsync() is true)
                continue;

            using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
            command.Parameters.Clear();
            command.CommandText = await reader.ReadToEndAsync();
            await command.ExecuteNonQueryAsync();

            command.CommandText = "insert into stone_free.schema_migrations (name) values ($1)";
            command.Parameters.Add(new NpgsqlParameter { Value = name });
            await command.ExecuteNonQueryAsync();
        }

        await transaction.CommitAsync();
    }
}
