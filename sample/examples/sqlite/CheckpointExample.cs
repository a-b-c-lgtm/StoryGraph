using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using Microsoft.Data.Sqlite;
using StoryGraphKit;

namespace StoryGraphSqliteExample;

public partial class CheckpointExample : Node
{
    const string RewardCommand = "Example.GrantCoin";

    internal sealed class Host(SqliteQuestStore? store = null, bool interrupt = false) : IStoryDurableHost
    {
        public bool Supports(string command) => store != null && command == RewardCommand;
        public object? Query(StoryCall call, StoryParticipantContext context) => null;
        public string ClockDomain => "example";
        public double Now(string domain) => 0;
        public void ConfigurePresentation(StoryPresentationRequest request) { }
        public StoryPresentationDecision Respond(StoryPresentationRequest request, StoryParticipantResponse response) =>
            new(true, true, response.Choice);
        public void ReleasePresentation(string requestId) { }

        public StoryOperationResult Reconcile(StoryDurableOperation operation, StoryParticipantContext context)
        {
            if (!Supports(operation.Command)) throw new InvalidOperationException("Unknown command: " + operation.Command);
            var result = store!.GrantCoinOnce(operation.Id);
            if (interrupt) throw new InvalidOperationException("Interrupted after durable grant");
            return result;
        }

        [StoryCallable(RewardCommand)]
        public static void GrantCoin() { } // The durable host executes effects through Reconcile.
    }

    public override void _Ready() => Callable.From(Run).CallDeferred();

    async void Run()
    {
        try
        {
            string[] args = OS.GetCmdlineUserArgs();
            if (args is ["--checkpoint-benchmark", string backend, string output])
                await CheckpointBatchBenchmark.Run(this, backend, output);
            else if (args is ["--sqlite-recovery", string stage, string database])
                VerifyRecovery(stage, database);
            else
                Demo(args is [string path] ? path : ProjectSettings.GlobalizePath("user://sqlite-quest-example.db"));
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Collect();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Callable.From(Finish).CallDeferred();
        }
        catch (Exception error)
        {
            GD.PrintErr(error);
            GetTree().Quit(1);
        }
    }

    static StoryGraph Quest()
    {
        var graph = new StoryGraph { Title = "coin-quest", Catalog = new() };
        graph.Beats.Add(new() { Id = "entry", Kind = StoryBeat.BeatKind.Entry });
        graph.Beats.Add(new() { Id = "reward", Kind = StoryBeat.BeatKind.Actions,
            Actions = new() { new() { Kind = StoryAction.ActionKind.CallCommand, Call = new() { CommandId = RewardCommand } } } });
        graph.Beats.Add(new() { Id = "end", Kind = StoryBeat.BeatKind.Finish });
        graph.Links.Add(new() { From = "entry", To = "reward" });
        graph.Links.Add(new() { From = "reward", To = "end" });
        return graph;
    }

    static StoryDurableRunner Runner(SqliteQuestStore store, bool interrupt = false)
    {
        var graph = Quest();
        var bindings = new StoryResourceCheckpointBindings(resource => ((StoryGraph)resource).Title);
        var host = new Host(store, interrupt);
        return store.LoadCheckpoint("coin-quest") is {} checkpoint
            ? StoryDurableRunner.FromCheckpoint(graph, bindings, store, host, checkpoint)
            : new StoryDurableRunner(graph, bindings, store, host, "coin-quest", "campaign");
    }

    static void Demo(string path)
    {
        using var store = new SqliteQuestStore(path);
        var runner = Runner(store);
        if (!runner.DurableInfo.HasCheckpoint) runner.Start();
        else if (runner.Active) runner.Resume();
        GD.Print($"SQLite quest {runner.DurableInfo.State}; coins: {store.Coins}");
    }

    static void VerifyRecovery(string stage, string path)
    {
        using var store = new SqliteQuestStore(path);
        if (stage == "interrupt")
        {
            var runner = Runner(store, interrupt: true);
            bool interrupted = false;
            try { runner.Start(); }
            catch (InvalidOperationException error) when (error.Message == "Interrupted after durable grant")
            { interrupted = true; }
            Check(interrupted && store.Coins == 1 &&
                store.LoadCheckpoint("coin-quest")?.Operation?.Status == StoryOperationStatus.Suspended,
                "Intent and reward receipt survive interruption before runner completion");
            VerifyRollback(store, path);
        }
        else if (stage == "restore")
        {
            var restored = Runner(store);
            restored.Resume();
            Check(store.Coins == 1 && !restored.Active &&
                store.LoadCheckpoint("coin-quest")?.Interpreter.State == StoryExecution.ExecutionState.Finished,
                "A fresh process finishes the quest without paying its reward again");
        }
        else throw new ArgumentException("Unknown recovery stage: " + stage);
    }

    static void VerifyRollback(SqliteQuestStore store, string path)
    {
        var checkpoint = store.LoadCheckpoint("coin-quest")!;
        long revision = checkpoint.Revision++;
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
        connection.Open();
        using var setup = connection.CreateCommand();
        setup.CommandText = """
            CREATE TRIGGER reject_checkpoint BEFORE INSERT ON checkpoints
            BEGIN SELECT RAISE(ABORT, 'test rollback'); END;
            """;
        setup.ExecuteNonQuery();
        var fact = new FactDefinition { Id = "rollback-test" };
        bool rejected = false;
        try { store.Commit(revision, checkpoint, new Dictionary<string, long> { [fact.Id] = 0 },
            new Dictionary<string, bool> { [fact.Id] = true }); }
        catch (SqliteException error) when (error.SqliteErrorCode == 19) { rejected = true; }
        setup.CommandText = "DROP TRIGGER reject_checkpoint";
        setup.ExecuteNonQuery();
        Check(rejected && store.Read(checkpoint.Scope, fact).Version == 0 &&
            store.LoadCheckpoint(checkpoint.Execution)?.Revision == revision,
            "A checkpoint write failure rolls back its fact patch");
    }

    static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        GD.Print("PASS · " + message);
    }

    internal static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    void Finish()
    {
        Collect();
        GetTree().Quit();
    }
}
