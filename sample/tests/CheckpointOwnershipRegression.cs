using System;
using System.Collections.Generic;
using System.Text.Json;
using StoryGraphKit;

namespace StoryGraphSdkTests;

internal static class CheckpointOwnershipRegression
{
    sealed class Store : IStoryDurableStore
    {
        readonly Dictionary<string, StoryVersionedFact> _facts = new();
        public readonly List<long> Commits = new();
        public StoryDurableCheckpoint? Saved;
        public StoryDurableCheckpoint? Retained;
        public long RejectRevision;
        public StoryVersionedFact Read(string scope, FactDefinition fact) =>
            _facts.GetValueOrDefault(fact.Id, new(fact.DefaultValue, 0));

        public void Commit(long expectedRevision, StoryDurableCheckpoint checkpoint,
            IReadOnlyDictionary<string,long> reads, IReadOnlyDictionary<string,bool> writes)
        {
            if ((Saved?.Revision ?? 0) != expectedRevision || checkpoint.Revision != expectedRevision + 1)
                throw new Exception("Checkpoint revision conflict.");
            bool reject = checkpoint.Revision == RejectRevision;
            if (!reject)
            {
                Saved = JsonSerializer.Deserialize<StoryDurableCheckpoint>(JsonSerializer.Serialize(checkpoint))!;
                foreach (var read in reads)
                {
                    if (_facts.GetValueOrDefault(read.Key, new(false, 0)).Version != read.Value)
                        throw new Exception("Fact revision conflict.");
                }
                foreach (var write in writes)
                    _facts[write.Key] = new(write.Value, _facts.GetValueOrDefault(write.Key, new(false, 0)).Version + 1);
                Commits.Add(checkpoint.Revision);
            }
            Retained = checkpoint;
            Mutate(checkpoint);
            if (reject) throw new InvalidOperationException("Injected commit rejection.");
        }
    }

    sealed class Host : IStoryDurableHost
    {
        public StoryPresentationRequest? Configured;
        public string? ReceivedText;
        public double Time;
        public string ClockDomain => "fixture";
        public double Now(string domain) => Time;
        public bool Supports(string command) => false;
        public object? Query(StoryCall call, StoryParticipantContext context) => null;
        public StoryOperationResult Reconcile(StoryDurableOperation operation, StoryParticipantContext context) =>
            throw new Exception("Only built-in timers are used in this fixture.");
        public void ConfigurePresentation(StoryPresentationRequest request)
        {
            request.Audience.Add("local");
            request.RequiredParticipants.Add("local");
            request.ControlParticipants.Add("local");
            Configured = request;
        }
        public StoryPresentationDecision Respond(StoryPresentationRequest request, StoryParticipantResponse response)
        {
            ReceivedText = request.Text;
            return new(true, true, response.Choice);
        }
        public void ReleasePresentation(string requestId) { }
    }

    static void Mutate(StoryDurableCheckpoint checkpoint)
    {
        checkpoint.Revision = -1;
        checkpoint.Context.Group = "changed by consumer";
        checkpoint.Interpreter.Revisions.Clear();
        checkpoint.Interpreter.Current.Inputs.Clear();
        foreach (var frame in checkpoint.Interpreter.Stack) frame.Inputs.Clear();
        checkpoint.Interpreter.Stack.Clear();
        checkpoint.Interpreter.Values.Clear();
        if (checkpoint.Presentation is {} request)
        {
            request.Text = "changed by consumer";
            request.Choices.Clear();
            request.Audience.Clear();
            request.RequiredParticipants.Clear();
            request.ControlParticipants.Clear();
            request.Context.Group = "changed by consumer";
        }
        if (checkpoint.Operation is {} operation)
        {
            operation.Id = "changed by consumer";
            operation.Deadline = -1;
            operation.Arguments.Add("changed by consumer");
        }
    }

    internal static void Run(Action<bool,string> check)
    {
        var parent = StoryPerformance.Graph(3, identity: "ownership-root");
        var child = StoryPerformance.Graph(5, catalog: parent.Catalog, identity: "ownership-child");
        var fact = new FactDefinition { Id = "ownership.fact" };
        parent.Catalog.Facts.Add(fact);
        child.FactAccess.Add(new() { Fact = fact, Access = FactBinding.Permission.ReadWrite });
        parent.Inputs.Add(new() { Name = "parent input", DefaultValue = new() { Text = "root" } });
        child.Inputs.Add(new() { Name = "child input", DefaultValue = new() { Text = "child" } });
        parent.Beats[1].Kind = StoryBeat.BeatKind.CallGraph;
        parent.Beats[1].CalledGraph = child;
        parent.Links[1].ResponseId = "done";
        child.Beats[1].Text = "Original dialogue";
        child.Beats[2].Kind = StoryBeat.BeatKind.Actions;
        child.Beats[2].Actions.Add(new() { Kind = StoryAction.ActionKind.SetFact, Fact = fact });
        child.Beats[2].Actions.Add(new() { Kind = StoryAction.ActionKind.Wait, Seconds = 10 });

        var store = new Store();
        var host = new Host();
        var codec = StoryPerformance.Codec();
        var context = new StoryParticipantContext { Group = "original group" };
        var runner = new StoryDurableRunner(parent, codec, store, host, "owner", "campaign", context);
        var notifications = new List<long>();
        runner.DurableChanged += change => notifications.Add(change.Info.Revision);
        runner.Start();
        var first = runner.LastDurable!;
        string Serialize(StoryDurableCheckpoint checkpoint) => JsonSerializer.Serialize(checkpoint);
        check(Serialize(first) == Serialize(store.Saved!) && first.Interpreter.Stack.Count == 1 &&
            first.Interpreter.Current.Inputs.Count == 1 && first.Interpreter.Stack[0].Inputs.Count == 1,
            "Store mutation cannot alter the committed nested checkpoint");
        Mutate(store.Retained!);
        Mutate(first);
        var view = runner.Presentation!;
        view.RequiredParticipants.Clear();
        host.Configured!.Text = "changed after configure";
        host.Configured.RequiredParticipants.Clear();
        context.Group = "changed after construction";
        check(Serialize(runner.LastDurable!) == Serialize(store.Saved!) &&
            runner.Presentation!.RequiredParticipants.Count == 1,
            "Retained host requests and public checkpoint mutations stay detached");

        store.RejectRevision = 3;
        bool rejected = false;
        try { runner.Respond(runner.DurableInfo.PresentationId, new("local")); }
        catch (InvalidOperationException error) when (error.Message == "Injected commit rejection.") { rejected = true; }
        check(rejected && !runner.Active && host.ReceivedText == "Original dialogue" && notifications.Count == 2 &&
            notifications[1] == 2 && runner.LastDurable!.Presentation!.Completed && runner.Operation == null &&
            Serialize(runner.LastDurable!) == Serialize(store.Saved!) && !store.Read("campaign", fact).Value,
            "A rejected intent preserves the successful acknowledgement and leaves its facts uncommitted");

        store.RejectRevision = 0;
        var incoming = runner.LastDurable!;
        var restored = StoryDurableRunner.FromCheckpoint(parent, codec, store, host, incoming);
        Mutate(incoming);
        restored.Resume();
        var operation = restored.Operation!;
        var exposedOperation = restored.Operation!;
        exposedOperation.Arguments.Add("changed");
        exposedOperation.Deadline = -2;
        check(operation.Deadline == 10 && operation.Arguments.Count == 0 &&
            Serialize(restored.LastDurable!) == Serialize(store.Saved!) && store.Read("campaign", fact).Value,
            "Restore and detached operation views preserve the saved intent and fact patch");
        host.Time = 10;
        restored.Resume();
        check(string.Join(",", store.Commits) == "1,2,3,4,5" &&
            restored.Presentation?.Text == "Benchmark dialogue." && Serialize(restored.LastDurable!) == Serialize(store.Saved!),
            "Recovery preserves commit order through intent, completion, and the next presentation");
    }
}
