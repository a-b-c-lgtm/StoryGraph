using Godot;
using System;
using System.Runtime.CompilerServices;
using StoryGraphKit;
using StoryGraphKit.Diagnostics;

namespace StoryGraphSdkTests;

internal static class SnapshotRegression
{
    sealed class Host : IStoryDurableHost
    {
        public bool Supports(string command) => false;
        public object? Query(StoryCall call, StoryParticipantContext context) => null;
        public string ClockDomain => "snapshot-test";
        public double Now(string clock) => 0;
        public StoryOperationResult Reconcile(StoryDurableOperation operation, StoryParticipantContext context) =>
            new(StoryOperationStatus.Suspended);
        public void ConfigurePresentation(StoryPresentationRequest request) { }
        public StoryPresentationDecision Respond(StoryPresentationRequest request, StoryParticipantResponse response) =>
            new(true, true, response.Choice);
        public void ReleasePresentation(string requestId) { }
    }

    sealed class MutatingEffects : IStoryEffects
    {
        public void Call(StoryAction action) => action.Seconds = 999;
    }

    public static void Run(Action<bool, string> check)
    {
        using var profile = StoryProfiler.Start("snapshot-test");
        const string childPath = "user://snapshot-child.tres";
        var childSource = StoryPerformance.Graph(3, identity: "child");
        childSource.Beats[1].Text = "child version A";
        check(ResourceSaver.Save(childSource, childPath) == Error.Ok, "Save initial child for snapshot reload");
        var child = GD.Load<StoryGraph>(childPath);
        var parent = StoryPerformance.Graph(4, catalog: child.Catalog, identity: "parent");
        var input = new StoryInput { Name = "entrance", DefaultValue = new StoryArgument { Text = "A" } };
        parent.Inputs.Add(input);
        var choice = parent.Beats[1];
        choice.Kind = StoryBeat.BeatKind.Choice;
        choice.Choices.Add(new() { Id = "child", Text = "Call child" });
        choice.Choices.Add(new() { Id = "exit", Text = "Exit" });
        var call = parent.Beats[2];
        call.Kind = StoryBeat.BeatKind.CallGraph;
        call.CalledGraph = child;
        parent.Links[1].ResponseId = "child";
        parent.Links[2].ResponseId = "done";
        parent.Links.Add(new() { From = choice.Id, To = parent.Beats[3].Id, ResponseId = "exit" });

        var latest = VerifyOverlappingVersions(parent, childSource, childPath, profile, check);
        StoryPerformance.Collect();
        check(profile.Sample().ExecutionCopies == 2, "Dropping the last old runner releases its root and child snapshot");
        GC.KeepAlive(latest);
        DirAccess.RemoveAbsolute(childPath);

        var timer = StoryPerformance.Graph(3, timer: true);
        var effects = new MutatingEffects();
        var execution = new StoryExecution(timer, effects);
        execution.Start();
        var view = execution.PendingAction!;
        view.Seconds = 999;
        check(execution.PendingAction!.Seconds == 10, "Effect callbacks and pending action views cannot change a wait");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static StoryDurableRunner VerifyOverlappingVersions(StoryGraph parent, StoryGraph childSource,
        string childPath, StoryProfiler profile, Action<bool, string> check)
    {
        StoryDurableRunner Start(string id, string text)
        {
            var host = new Host();
            var runner = new StoryDurableRunner(parent, StoryPerformance.Codec(), new StoryPerformance.Host(),
                host, id, id, inputs: new[] { new StoryInputValue { Input = parent.Inputs[0], Value = new() { Text = text } } });
            runner.Start();
            return runner;
        }

        var first = Start("first", "first input");
        var second = Start("second", "second input");
        check(ReferenceEquals(first.Execution.ProfileSnapshot, second.Execution.ProfileSnapshot) &&
            profile.Sample().ExecutionCopies == 2, "Two durable runners share one closure with a root and child");
        var originalSave = first.LastDurable!;
        string Input(StoryDurableRunner runner) =>
            StoryPerformance.Codec().Decode(runner.LastDurable!.Interpreter.Current.Inputs["entrance"]).Text;
        check(Input(first) == "first input" && Input(second) == "second input",
            "Each runner checkpoints its own input values");

        var view = first.Execution.Current;
        view.Choices[0].Text = "changed choice";
        var graphView = first.Execution.CurrentGraph;
        check(GraphValidator.Errors(graphView).Count == 0, "Detached graph views preserve the shared catalog topology");
        graphView.Inputs[0].Name = "changed input";
        graphView.Beats[2].CalledGraph!.Beats[1].Text = "changed child view";
        check(second.Execution.Current.Choices[0].Text == "Call child" &&
            second.Execution.CurrentGraph.Inputs[0].Name == "entrance",
            "Mutable inspection views do not write into a shared snapshot");

        childSource.Beats[1].Text = "child version B";
        check(ResourceSaver.Save(childSource, childPath) == Error.Ok, "Save an edited child graph to disk");
        var reloaded = ResourceLoader.Load<StoryGraph>(childPath, cacheMode: ResourceLoader.CacheMode.ReplaceDeep);
        check(reloaded == parent.Beats[2].CalledGraph && reloaded.Beats[1].Text == "child version B",
            "In-place Godot reload updates the original child resource");
        var latest = Start("latest", "latest input");
        check(!ReferenceEquals(latest.Execution.ProfileSnapshot, first.Execution.ProfileSnapshot) &&
            profile.Sample().ExecutionCopies == 4, "Reload publishes a new closure while older executions retain theirs");

        first.Respond(first.Presentation!.Id, new("local", "child"));
        second.Respond(second.Presentation!.Id, new("local", "exit"));
        latest.Respond(latest.Presentation!.Id, new("local", "child"));
        check(first.Presentation!.Text == "child version A" && !second.Active &&
            latest.Presentation!.Text == "child version B", "Old and new runners progress independently through pinned child versions");
        check(first.LastDurable!.Interpreter.Revisions["child"] == originalSave.Interpreter.Revisions["child"] &&
            latest.LastDurable!.Interpreter.Revisions["child"] != originalSave.Interpreter.Revisions["child"],
            "Checkpoint revisions stay pinned to the snapshot each runner executes");
        return latest;
    }
}
