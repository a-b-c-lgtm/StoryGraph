using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using StoryGraphKit;

namespace StoryGraphSqliteExample;

/// <summary>A single-owner SQLite adapter. Use a local database file and serialize calls on the host owner.</summary>
public sealed class SqliteQuestStore : IStoryDurableStore, IDisposable
{
    readonly SqliteConnection _connection;

    // The benchmark reads these counters outside the measured commit.
    internal long Commits { get; private set; }
    internal long SerializationTicks { get; private set; }
    internal long TransactionTicks { get; private set; }
    internal long CheckpointBytesWritten { get; private set; }
    internal string EngineVersion => _connection.ServerVersion;

    public SqliteQuestStore(string path)
    {
        _connection = new(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        try
        {
            _connection.Open();
            using var wal = Command("PRAGMA journal_mode=WAL");
            if (!string.Equals(wal.ExecuteScalar() as string, "wal", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The quest store requires SQLite WAL mode.");
            using var setup = Command("""
                PRAGMA synchronous=FULL;
                CREATE TABLE IF NOT EXISTS checkpoints (
                    execution TEXT PRIMARY KEY, scope TEXT NOT NULL, revision INTEGER NOT NULL, json TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS facts (
                    scope TEXT NOT NULL, fact TEXT NOT NULL, value INTEGER NOT NULL, version INTEGER NOT NULL,
                    PRIMARY KEY(scope, fact)
                );
                CREATE TABLE IF NOT EXISTS reward_receipts (operation TEXT PRIMARY KEY);
                CREATE TABLE IF NOT EXISTS wallet (id INTEGER PRIMARY KEY CHECK(id = 1), coins INTEGER NOT NULL);
                INSERT OR IGNORE INTO wallet VALUES(1, 0);
                """);
            setup.ExecuteNonQuery();
        }
        catch
        {
            _connection.Dispose();
            throw;
        }
    }

    public StoryDurableCheckpoint? LoadCheckpoint(string execution)
    {
        using var command = Command("SELECT json FROM checkpoints WHERE execution=$execution");
        command.Parameters.AddWithValue("$execution", execution);
        return command.ExecuteScalar() is string json ? JsonSerializer.Deserialize<StoryDurableCheckpoint>(json) : null;
    }

    public StoryVersionedFact Read(string scope, FactDefinition fact)
    {
        using var command = Command("SELECT value, version FROM facts WHERE scope=$scope AND fact=$fact");
        command.Parameters.AddWithValue("$scope", scope);
        command.Parameters.AddWithValue("$fact", fact.Id);
        using var row = command.ExecuteReader();
        return row.Read() ? new(row.GetBoolean(0), row.GetInt64(1)) : new(fact.DefaultValue, 0);
    }

    public void Commit(long expectedRevision, StoryDurableCheckpoint checkpoint,
        IReadOnlyDictionary<string,long> reads, IReadOnlyDictionary<string,bool> writes)
    {
        if (expectedRevision < 0 || checkpoint.Revision != checked(expectedRevision + 1))
            throw new InvalidOperationException("Invalid checkpoint revision.");

        long start = Stopwatch.GetTimestamp();
        string json = JsonSerializer.Serialize(checkpoint);
        long serialized = Stopwatch.GetTimestamp();

        using var transaction = _connection.BeginTransaction(deferred: false);
        using (var current = Command("SELECT revision, scope FROM checkpoints WHERE execution=$execution", transaction))
        {
            current.Parameters.AddWithValue("$execution", checkpoint.Execution);
            using var row = current.ExecuteReader();
            bool exists = row.Read();
            if ((exists ? row.GetInt64(0) : 0) != expectedRevision ||
                exists && row.GetString(1) != checkpoint.Scope)
                throw new InvalidOperationException("Checkpoint revision or scope conflict.");
        }

        if (reads.Count != 0)
        {
            using var validate = Command("SELECT version FROM facts WHERE scope=$scope AND fact=$fact", transaction);
            validate.Parameters.AddWithValue("$scope", checkpoint.Scope);
            var id = validate.Parameters.Add("$fact", SqliteType.Text);
            foreach (var read in reads)
            {
                id.Value = read.Key;
                long version = validate.ExecuteScalar() is long value ? value : 0;
                if (version != read.Value) throw new InvalidOperationException("Fact version conflict: " + read.Key);
            }
        }

        if (writes.Count != 0)
        {
            using var update = Command("""
                INSERT INTO facts VALUES ($scope, $fact, $value, 1)
                ON CONFLICT(scope, fact) DO UPDATE SET value=excluded.value, version=facts.version+1
                """, transaction);
            update.Parameters.AddWithValue("$scope", checkpoint.Scope);
            var id = update.Parameters.Add("$fact", SqliteType.Text);
            var value = update.Parameters.Add("$value", SqliteType.Integer);
            foreach (var write in writes)
            {
                id.Value = write.Key;
                value.Value = write.Value ? 1 : 0;
                update.ExecuteNonQuery();
            }
        }

        using (var save = Command("""
            INSERT INTO checkpoints VALUES ($execution, $scope, $revision, $json)
            ON CONFLICT(execution) DO UPDATE SET revision=excluded.revision, json=excluded.json
            """, transaction))
        {
            save.Parameters.AddWithValue("$execution", checkpoint.Execution);
            save.Parameters.AddWithValue("$scope", checkpoint.Scope);
            save.Parameters.AddWithValue("$revision", checkpoint.Revision);
            save.Parameters.AddWithValue("$json", json);
            save.ExecuteNonQuery();
        }

        transaction.Commit();
        TransactionTicks += Stopwatch.GetTimestamp() - serialized;
        SerializationTicks += serialized - start;
        CheckpointBytesWritten += System.Text.Encoding.UTF8.GetByteCount(json);
        Commits++;
    }

    /// <summary>The game effect and its receipt commit together. A retry returns the same result.</summary>
    public StoryOperationResult GrantCoinOnce(string operation)
    {
        if (string.IsNullOrEmpty(operation)) throw new ArgumentException("Operation ID required.", nameof(operation));
        using var transaction = _connection.BeginTransaction(deferred: false);
        using var receipt = Command("INSERT INTO reward_receipts VALUES ($operation) ON CONFLICT DO NOTHING", transaction);
        receipt.Parameters.AddWithValue("$operation", operation);
        if (receipt.ExecuteNonQuery() == 1)
        {
            using var grant = Command("UPDATE wallet SET coins=coins+1 WHERE id=1", transaction);
            grant.ExecuteNonQuery();
        }
        transaction.Commit();
        return new(StoryOperationStatus.Completed, Result: "coin granted");
    }

    public long Coins
    {
        get
        {
            using var command = Command("SELECT coins FROM wallet WHERE id=1");
            return (long)command.ExecuteScalar()!;
        }
    }

    SqliteCommand Command(string sql, SqliteTransaction? transaction = null)
    {
        var command = _connection.CreateCommand();
        command.CommandText = sql;
        command.Transaction = transaction;
        return command;
    }

    public void Dispose() => _connection.Dispose();
}
