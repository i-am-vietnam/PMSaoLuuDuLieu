using System.Globalization;
using Microsoft.Data.Sqlite;
using SmartBackupMove.Infrastructure.Storage;

namespace SmartBackupMove.Infrastructure.Persistence;

internal sealed class SqliteDatabase(BackupStoreSession session, SqliteConnection connection)
{
    internal SqliteConnection Connection { get; } = connection;
    internal BackupStoreSession Session { get; } = session;
    internal Task<T> RunAsync<T>(Func<T> action, CancellationToken ct) => Session.RunAsync(action, ct);

    internal static Task<SqliteDatabase> OpenAsync(BackupStoreSession session, CancellationToken ct, Action? beforeWriteOpen = null) => session.RunAsync(() =>
    {
        var path = session.ProtectDatabaseFile("catalog.db", create: true);
        foreach (var name in new[] { "catalog.db-wal", "catalog.db-shm", "catalog.db-journal" })
            session.ProtectDatabaseFile(name, create: false);
        var builder = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false, DefaultTimeout = 2, Mode = SqliteOpenMode.ReadOnly };
        var version = 0;
        using (var probe = new SqliteConnection(builder.ToString()))
        {
            probe.Open();
            probe.CreateCollation("WINDOWS_PATH",StringComparer.OrdinalIgnoreCase.Compare);
            using var command = probe.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='SchemaInfo';";
            if (Convert.ToInt64(command.ExecuteScalar()) != 0)
            {
                command.CommandText = "SELECT Version FROM SchemaInfo;";
                using var reader = command.ExecuteReader();
                if (!reader.Read()) throw new IOException("SchemaInfo trống; từ chối sửa catalog.");
                version = reader.GetInt32(0);
                if (reader.Read() || version < 1) throw new IOException("SchemaInfo không hợp lệ.");
                if (version > 4) throw new NotSupportedException($"Catalog version {version} mới hơn phiên bản hỗ trợ 4; không hạ cấp.");
            }
            else
            {
                command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE name NOT LIKE 'sqlite_%';";
                if (Convert.ToInt64(command.ExecuteScalar()) != 0)
                    throw new IOException("Catalog lạ thiếu SchemaInfo; không sửa hoặc ghi đè.");
            }
        }
        ct.ThrowIfCancellationRequested();
        beforeWriteOpen?.Invoke();
        foreach (var name in new[] { "catalog.db-wal", "catalog.db-shm", "catalog.db-journal" })
            session.ProtectDatabaseFile(name,create:true);
        builder.Mode = SqliteOpenMode.ReadWrite;
        var connection = new SqliteConnection(builder.ToString());
        try
        {
            connection.Open();
            connection.CreateCollation("WINDOWS_PATH",StringComparer.OrdinalIgnoreCase.Compare);
            var database = new SqliteDatabase(session, connection);
            database.Execute("PRAGMA foreign_keys=ON; PRAGMA journal_mode=WAL; PRAGMA synchronous=FULL;");
            using var transaction = connection.BeginTransaction();
            if (version == 0) database.Execute(CatalogSchema.Version1Sql, transaction);
            if (version < 2) database.Execute(CatalogSchema.Version2Sql, transaction);
            if (version < 3) database.Execute(CatalogSchema.Version3Sql, transaction);
            if (version < 4) database.Execute(CatalogSchema.Version4Sql, transaction);
            ct.ThrowIfCancellationRequested();
            transaction.Commit();
            session.Own(connection);
            return database;
        }
        catch { connection.Dispose(); throw; }
    }, ct);

    internal SqliteCommand Command(string sql, SqliteTransaction? transaction = null, params (string Name, object? Value)[] parameters)
    {
        var command = Connection.CreateCommand();
        command.CommandText = sql;
        command.Transaction = transaction;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value switch
            {
                null => DBNull.Value,
                Guid id => id.ToString(),
                DateTimeOffset time => time.ToString("O", CultureInfo.InvariantCulture),
                Enum state => state.ToString(),
                _ => value
            });
        return command;
    }

    internal int Execute(string sql, SqliteTransaction? transaction = null, params (string Name, object? Value)[] parameters)
    {
        using var command = Command(sql, transaction, parameters);
        return command.ExecuteNonQuery();
    }
    internal object? Scalar(string sql, SqliteTransaction? transaction = null, params (string Name, object? Value)[] parameters)
    {
        using var command = Command(sql, transaction, parameters);
        return command.ExecuteScalar();
    }
}
