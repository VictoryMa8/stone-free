global using NPoco;
using System.Reflection;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Npgsql;

namespace StoneFree;

internal sealed class Db(string connectionString)
{
    public string ConnectionString { get; } = connectionString;

    public Database Open() => new(ConnectionString, DatabaseType.PostgreSQL, NpgsqlFactory.Instance)
        { EnableAutoSelect = false };
}

internal static class Migrator
{
    public static async Task Run(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var command = connection.CreateCommand();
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

internal sealed class PostgresKeyRepository(Db db) : IXmlRepository
{
    public IReadOnlyCollection<XElement> GetAllElements()
    {
        using var database = db.Open();
        return database.Fetch<string>("select xml from stone_free.data_protection_keys").Select(XElement.Parse).ToList();
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        using var database = db.Open();
        database.Execute("""
            insert into stone_free.data_protection_keys (name, xml) values (@0, @1)
            on conflict (name) do update set xml = excluded.xml
            """, friendlyName, element.ToString(SaveOptions.DisableFormatting));
    }
}
