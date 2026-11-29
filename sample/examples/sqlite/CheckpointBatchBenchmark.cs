using Godot;
using Microsoft.Data.Sqlite;
using StoryGraphKit;
using StoryGraphKit.Diagnostics;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using FileAccess = System.IO.FileAccess;

namespace StoryGraphSqliteExample;

internal static class CheckpointBatchBenchmark
{
    const int Warmups = 4;
    const int Measurements = 20;

    sealed class Bindings : IStoryCheckpointBindings
    {
        readonly StoryResourceCheckpointBindings _codec = new StoryResourceCheckpointBindings(resource => ((StoryGraph)resource).Title);
        readonly Dictionary<StoryGraph, string> _revisions;
        internal Bindings(StoryGraph graph) => _revisions = StoryGraphCalls.Graphs(graph)
            .ToDictionary(member => member, member => _codec.Revision(member));
        public string GraphId(StoryGraph graph) => graph.Title;
        public string Revision(StoryGraph graph) => _revisions[graph];
        public string Encode(StoryArgument argument) => _codec.Encode(argument);
        public StoryArgument Decode(string value) => _codec.Decode(value);
    }

    sealed record Fact(bool Value, long Version);
    sealed record Quest(StoryDurableCheckpoint Checkpoint, Dictionary<string, Fact> Facts);
    sealed record Campaign(Dictionary<string, string> World, Dictionary<string, Quest> Quests);

    readonly record struct Counters(long Commits, long SerializationTicks, long StorageTicks, long PayloadBytes);

    interface IBenchmarkStore : IStoryDurableStore, IDisposable
    {
        Counters Metrics { get; }
        int? DocumentBytes { get; }
        string? EngineVersion { get; }
        int[] CheckpointSizes(int expected);
    }

    // Matches the existing whole-file baseline. Retain the same campaign
    // document and write/flush/replace policy for the side-by-side trial.
    sealed class FileStore(string path, Dictionary<string, string> world) : IBenchmarkStore
    {
        Campaign _state = new(world, new());
        long _commits, _serializationTicks, _ioTicks, _bytes;
        int _lastSaveBytes;
        public Counters Metrics => new(_commits, _serializationTicks, _ioTicks, _bytes);
        public int? DocumentBytes => _lastSaveBytes;
        public string? EngineVersion => null;

        public StoryVersionedFact Read(string scope, FactDefinition fact) =>
            _state.Quests.TryGetValue(scope, out var quest) && quest.Facts.TryGetValue(fact.Id, out var previous)
                ? new(previous.Value, previous.Version) : new(fact.DefaultValue, 0);

        public void Commit(long expected, StoryDurableCheckpoint checkpoint, IReadOnlyDictionary<string, long> reads,
            IReadOnlyDictionary<string, bool> writes)
        {
            _state.Quests.TryGetValue(checkpoint.Scope, out var previous);
            if ((previous?.Checkpoint.Revision ?? 0) != expected ||
                checkpoint.Revision != expected + 1 || previous != null && previous.Checkpoint.Execution != checkpoint.Execution)
                throw new InvalidOperationException("Checkpoint revision conflict.");
            var facts = new Dictionary<string, Fact>(previous?.Facts ?? new());
            foreach (var read in reads)
                if ((facts.GetValueOrDefault(read.Key)?.Version ?? 0) != read.Value)
                    throw new InvalidOperationException("Fact version conflict.");
            foreach (var write in writes)
                facts[write.Key] = new(write.Value, (facts.GetValueOrDefault(write.Key)?.Version ?? 0) + 1);
            var quests = new Dictionary<string, Quest>(_state.Quests) { [checkpoint.Scope] = new(checkpoint, facts) };
            var next = new Campaign(_state.World, quests);
            long start = Stopwatch.GetTimestamp();
            byte[] payload = JsonSerializer.SerializeToUtf8Bytes(next);
            _serializationTicks += Stopwatch.GetTimestamp() - start;

            start = Stopwatch.GetTimestamp();
            using (var stream = new FileStream(path + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(payload);
                stream.Flush(flushToDisk: true);
            }
            File.Move(path + ".tmp", path, overwrite: true);
            _ioTicks += Stopwatch.GetTimestamp() - start;
            _bytes += payload.Length;
            _lastSaveBytes = payload.Length;
            _state = next;
            _commits++;
        }

        public int[] CheckpointSizes(int expected)
        {
            using var reopened = JsonDocument.Parse(File.ReadAllBytes(path));
            if (reopened.RootElement.GetProperty("Quests").EnumerateObject().Count() != expected)
                throw new InvalidOperationException("Persisted save did not contain all quests.");
            return _state.Quests.Values
                .Select(quest => JsonSerializer.SerializeToUtf8Bytes(quest.Checkpoint).Length).Order().ToArray();
        }

        public void Dispose() => File.Delete(path);
    }

    sealed class SqliteStore : IBenchmarkStore
    {
        readonly SqliteQuestStore _store;

        public SqliteStore(string path, Dictionary<string, string> world)
        {
            // Seed unrelated world data once. A quest commit only updates
            // the checkpoint and its changed facts.
            using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
            {
                connection.Open();
                using var transaction = connection.BeginTransaction();
                using var seed = connection.CreateCommand();
                seed.Transaction = transaction;
                seed.CommandText = "CREATE TABLE world (id INTEGER PRIMARY KEY, json TEXT NOT NULL); INSERT INTO world VALUES (1, $world)";
                seed.Parameters.AddWithValue("$world", JsonSerializer.Serialize(world));
                seed.ExecuteNonQuery();
                transaction.Commit();
            }
            _store = new(path);
        }

        public Counters Metrics => new(_store.Commits, _store.SerializationTicks, _store.TransactionTicks, _store.CheckpointBytesWritten);
        public int? DocumentBytes => null;
        public string? EngineVersion => _store.EngineVersion;
        public StoryVersionedFact Read(string scope, FactDefinition fact) => _store.Read(scope, fact);
        public void Commit(long expected, StoryDurableCheckpoint checkpoint, IReadOnlyDictionary<string, long> reads,
            IReadOnlyDictionary<string, bool> writes) => _store.Commit(expected, checkpoint, reads, writes);

        public int[] CheckpointSizes(int expected) => Enumerable.Range(0, expected)
            .Select(i => _store.LoadCheckpoint($"quest-{i:D3}") ??
                throw new InvalidOperationException("Missing persisted quest."))
            .Select(checkpoint => JsonSerializer.SerializeToUtf8Bytes(checkpoint).Length).Order().ToArray();

        public void Dispose() => _store.Dispose();
    }

    static StoryGraph Graph(int facts, int depth, int inputsPerFrame)
    {
        var actor = new CharacterDefinition { Id = "speaker", DisplayName = "Speaker" };
        var catalog = new FactCatalog();
        for (int i = 0; i < facts; i++)
            catalog.Facts.Add(new FactDefinition { Id = $"campaign.fact.{i:D5}", Title = $"Fact {i}", DefaultValue = i % 3 == 0 });
        StoryGraph Frame(int level) => new()
        {
            Title = $"frame-{level}",
            Catalog = catalog,
            Cast = new() { actor },
            Inputs = new(Enumerable.Range(0, inputsPerFrame).Select(i => new StoryInput
            {
                Name = $"invocation-input-{i}",
                DefaultValue = new StoryArgument
                {
                    Text = $"Frame {level} / input \"{i}\" / chapter objective " + new string('x', 48),
                },
            })),
            Beats = new() { new() { Id = "entry", Kind = StoryBeat.BeatKind.Entry } }
        };
        void Append(StoryGraph graph, StoryBeat beat, string response = "")
        {
            graph.Links.Add(new() { From = graph.Beats[^1].Id, To = beat.Id, ResponseId = response });
            graph.Beats.Add(beat);
        }
        var child = Frame(depth);
        child.FactAccess.Add(new() { Fact = catalog.Facts[0], Access = FactBinding.Permission.ReadWrite });
        for (int i = 0; i < Warmups + Measurements + 3; i++)
        {
            if (i > 0)
                Append(child, new() { Id = $"action-{i}", Kind = StoryBeat.BeatKind.Actions,
                    Actions = new() { new() { Kind = StoryAction.ActionKind.SetFact, Fact = catalog.Facts[0], Value = i % 2 == 0 } } });
            Append(child, new() { Id = $"dialogue-{i}", Kind = StoryBeat.BeatKind.Dialogue, Character = actor,
                Text = $"Quest update {i}: return to the harbor after speaking with the keeper." });
        }
        Append(child, new() { Id = "finish", Kind = StoryBeat.BeatKind.Finish });
        for (int level = depth - 1; level >= 0; level--)
        {
            var parent = Frame(level);
            Append(parent, new() { Id = "call", Kind = StoryBeat.BeatKind.CallGraph, CalledGraph = child });
            Append(parent, new() { Id = "finish", Kind = StoryBeat.BeatKind.Finish }, "done");
            child = parent;
        }
        return child;
    }

    static double Phase(StoryProfileSnapshot snapshot, string phase) =>
        snapshot.Timings.TryGetValue(phase, out var timing) ? timing.TotalMs : 0;

    internal static async Task Run(Node owner, string mode, string output)
    {
        const int quests = 16, facts = 1024, depth = 8, inputs = 8, worldKiB = 256;
        var world = Enumerable.Range(0, worldKiB * 4)
            .ToDictionary(i => $"world-{i:D5}", i => $"Actor {i:D5}: " + new string((char)('a' + i % 26), 243));
        var graph = Graph(facts, depth, inputs);
        var codec = new Bindings(graph);
        var host = new CheckpointExample.Host();
        string savePath = output + ".save";
        if (File.Exists(savePath)) throw new InvalidOperationException("Benchmark save path already exists.");
        using IBenchmarkStore store = mode switch
        {
            "file" => new FileStore(savePath, world),
            "sqlite" => new SqliteStore(savePath, world),
            _ => throw new ArgumentException("Unknown benchmark backend: " + mode),
        };
        using var profile = StoryProfiler.Start("checkpoint-batch");
        var runners = Enumerable.Range(0, quests).Select(i =>
            new StoryDurableRunner(graph, codec, store, host, $"quest-{i:D3}", $"scope-{i:D3}")).ToArray();
        foreach (var runner in runners) runner.Start();

        var rows = new List<object>();
        for (int trial = -Warmups; trial < Measurements; trial++)
        {
            if (trial == 0) CheckpointExample.Collect();
            await owner.ToSignal(owner.GetTree(), SceneTree.SignalName.ProcessFrame);
            var prior = profile.Sample();
            var previous = store.Metrics;
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            foreach (var runner in runners)
                if (!runner.Respond(runner.DurableInfo.PresentationId, new("local")))
                    throw new InvalidOperationException("Could not advance quest.");
            long end = Stopwatch.GetTimestamp();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
            var after = profile.Sample();
            var current = store.Metrics;
            double total = Stopwatch.GetElapsedTime(start, end).TotalMilliseconds;
            double encoding = Phase(after, "checkpoint encoding") - Phase(prior, "checkpoint encoding");
            double hostTime = Phase(after, "host persistence") - Phase(prior, "host persistence");
            double serialization = Stopwatch.GetElapsedTime(previous.SerializationTicks, current.SerializationTicks).TotalMilliseconds;
            double storage = Stopwatch.GetElapsedTime(previous.StorageTicks, current.StorageTicks).TotalMilliseconds;
            long commits = current.Commits - previous.Commits;
            if (commits != quests * 2 || after.WaitingForPresentation != quests ||
                after.ExecutionCopies != depth + 1 || after.DroppedRecords != 0)
                throw new InvalidOperationException($"Unexpected workload: {commits} commits, {after.WaitingForPresentation} waiting, {after.ExecutionCopies} copies.");
            if (trial >= 0)
                rows.Add(new { trial, wall_ms = total, sdk_encoding_ms = encoding, sdk_other_ms = total - encoding - hostTime,
                    host_ms = hostTime, host_serialization_ms = serialization, storage_ms = storage,
                    host_other_ms = hostTime - serialization - storage, commits,
                    payload_bytes = current.PayloadBytes - previous.PayloadBytes, owner_allocated_bytes = allocated });
        }
        var data = new { quests, facts, depth, inputs, worldKiB, mode, sqlite_version = store.EngineVersion,
            document_bytes = store.DocumentBytes, checkpoint_bytes = store.CheckpointSizes(quests), rows };
        File.WriteAllText(output, JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
        foreach (var runner in runners) runner.Detach();
    }
}
