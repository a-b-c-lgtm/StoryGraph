using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Tasks;
using SignalHouseSample.Examples;
using StoryGraphKit;
using StoryGraphKit.Diagnostics;

namespace StoryGraphSdkTests;

public static class StoryPerformance
{
    internal sealed class Host : IStoryDurableHost, IStoryDurableStore
    {
        public StoryDurableCheckpoint? Saved;
        public int Commits;
        public double Time;
        public bool Supports(string command) => true;
        public object? Query(StoryCall call, StoryParticipantContext participants) => null;
        public StoryOperationResult Reconcile(StoryDurableOperation op, StoryParticipantContext context) => new(StoryOperationStatus.Completed);
        public string ClockDomain => "benchmark";
        public double Now(string domain) => Time;
        public void ConfigurePresentation(StoryPresentationRequest request) { }
        public StoryPresentationDecision Respond(StoryPresentationRequest request, StoryParticipantResponse response) => new(true, true);
        public void ReleasePresentation(string requestId) { }
        public StoryVersionedFact Read(string scope, FactDefinition fact) => new(fact.DefaultValue, 0);
        public void Commit(long revision, StoryDurableCheckpoint checkpoint, IReadOnlyDictionary<string, long> reads, IReadOnlyDictionary<string, bool> writes)
        {
            if (revision != (Saved?.Revision ?? 0)) throw new InvalidOperationException("Benchmark revision mismatch.");
            Commits++;
            Saved = checkpoint;
        }
    }

    internal static StoryGraph Graph(int beats, bool timer = false, FactCatalog? catalog = null, string identity = "root")
    {
        var character = new CharacterDefinition { Id = "keeper", DisplayName = "Keeper" };
        var graph = new StoryGraph { Title = identity, Catalog = catalog ?? new(), Cast = new() { character } };
        for (int i = 0; i < beats; i++)
        {
            var kind = i == 0 ? StoryBeat.BeatKind.Entry : i == beats - 1 ? StoryBeat.BeatKind.Finish : StoryBeat.BeatKind.Dialogue;
            var beat = new StoryBeat { Id = $"b{i}", Kind = kind, Text = "Benchmark dialogue.", Character = character };
            if (i == 1 && timer) { beat.Kind = StoryBeat.BeatKind.Actions; beat.Actions.Add(new() { Kind = StoryAction.ActionKind.Wait, Seconds = 10 }); }
            graph.Beats.Add(beat);
            if (i > 0) graph.Links.Add(new() { From = $"b{i-1}", To = beat.Id });
        }
        return graph;
    }

    internal static StoryResourceCheckpointBindings Codec() => new(resource => ((StoryGraph)resource).Title);
    internal static StoryDurableRunner Runner(StoryGraph graph, Host host, string id = "bench") =>
        new(graph, Codec(), host, host, id, "benchmark");

    public static async Task Run(Node owner, string output, string mode)
    {
        var rows = new Dictionary<string, object>();
        using var profiler = mode == "off" ? null : StoryProfiler.Start("benchmark", output + ".jsonl", 16384);
        StoryProfileOverlay? overlay = null;
        if (mode == "overlay") { overlay = new() { Profiler = profiler, AutoSample = false }; owner.AddChild(overlay); }
        void Measure(string name, int repetitions, Action action, bool warm = true)
        {
            if (warm) action();
            var times = new double[repetitions];
            var allocations = new long[repetitions];
            for (int i = 0; i < repetitions; i++)
            {
                long allocated = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                action();
                times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                allocations[i] = GC.GetAllocatedBytesForCurrentThread() - allocated;
            }
            Array.Sort(times); Array.Sort(allocations);
            rows[name] = new { repetitions, median_ms = times[times.Length/2], p95_ms = times[(int)Math.Ceiling(times.Length * .95)-1],
                median_allocated_bytes = allocations[allocations.Length/2], max_ms = times[^1] };
        }
        StoryProfileSnapshot? Sample()
        {
            var sample = profiler?.Sample();
            if (sample != null) overlay?.Display(sample);
            return sample;
        }

        var small = Graph(8);
        Measure("cold_first_dialogue_8", 1, () => Runner(small, new()).Start(), warm: false);
        foreach (int size in new[] { 8, 100, 1000 })
        {
            var graph = size == 8 ? small : Graph(size);
            Measure($"validate_{size}", 12, () => GraphValidator.Errors(graph));
            Measure($"first_dialogue_{size}", size == 1000 ? 8 : 16, () => Runner(graph, new()).Start());
            Collect();
        }
        var root = Graph(18);
        for (int i = 1; i < root.Beats.Count - 1; i++)
        {
            root.Beats[i].Kind = StoryBeat.BeatKind.CallGraph;
            root.Beats[i].CalledGraph = Graph(12, catalog: root.Catalog, identity: $"child{i}");
            root.Links[i].ResponseId = "done";
        }
        // Keep the authored fixture's managed wrappers alive across repeated native reflection.
        // Execution copies and their runners remain eligible for collection throughout this test.
        var closure = StoryGraphCalls.Graphs(root).SelectMany(graph =>
            new Resource[] { graph, graph.Catalog }.Concat(graph.Cast).Concat(graph.Beats).Concat(graph.Links)).ToArray();
        Measure("direct_closure_17", 12, () => Runner(root, new()).Start());
        Measure("on_demand_first_child", 12, () => Runner(root.Beats[1].CalledGraph!, new()).Start());
        GC.KeepAlive(closure);
        var live = Enumerable.Range(0, 32).Select(i => Runner(small, new(), $"parallel{i}")).ToArray();
        foreach (var runner in live) runner.Start();
        var shared = Sample();
        rows["shared_graph_runners"] = new { runners = live.Length, expected_copies = live.Length,
            observed_process_copies = shared?.ExecutionCopies };
        Array.Clear(live);

        var timer = Graph(4, timer: true);
        var host = new Host();
        var waiting = Runner(timer, host);
        waiting.Start();
        int initial = host.Commits;
        Measure("pending_timer_resume", 60, waiting.Resume);
        rows["pending_timer_commit_count_61_calls"] = host.Commits - initial;
        host.Time = 10; waiting.Resume();

        var dialogueHost = new Host();
        var dialogue = Runner(Graph(200), dialogueHost);
        dialogue.Start();
        int firstRevision = dialogueHost.Commits;
        Measure("dialogue_ack", 80, () => dialogue.Respond(dialogue.DurableInfo.PresentationId, new("local")));
        rows["commits_per_ack"] = (dialogueHost.Commits - firstRevision) / 81.0;
        var checkpoint = dialogueHost.Saved!;
        Measure("restore_dialogue_200", 12, () => StoryDurableRunner.FromCheckpoint(dialogue.Execution.ProfileSources.First(),
            Codec(), dialogueHost, dialogueHost, checkpoint));

        string save = output + ".store";
        var fileGraph = Graph(100);
        var fileStore = new DurableQuestStore(save);
        var fileRunner = new StoryDurableRunner(fileGraph, Codec(), fileStore, new Host(), "file", "benchmark");
        fileRunner.Start();
        Measure("file_dialogue_ack", 24, () => fileRunner.Respond(fileRunner.DurableInfo.PresentationId, new("local")));
        File.Delete(save);

        Collect();
        var heap = new List<object>();
        for (int cycle = 0; cycle < 5; cycle++)
        {
            ExerciseTeardown(small);
            await owner.ToSignal(owner.GetTree(), SceneTree.SignalName.ProcessFrame);
            Collect();
            var sample = Sample();
            heap.Add(new { cycle, managed_bytes = GC.GetTotalMemory(false), resources = Performance.GetMonitor(Performance.Monitor.ObjectResourceCount),
                process_bytes = System.Diagnostics.Process.GetCurrentProcess().WorkingSet64, copies = sample?.ExecutionCopies });
        }
        rows["teardown"] = heap;
        rows["dropped"] = Sample()?.DroppedRecords ?? 0;
        GC.KeepAlive(waiting); GC.KeepAlive(dialogue); GC.KeepAlive(fileRunner);
        overlay?.QueueFree();
        File.WriteAllText(output, JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true }));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void ExerciseTeardown(StoryGraph graph)
    {
        for (int i = 0; i < 30; i++)
        {
            var runner = Runner(graph, new(), $"teardown{i}");
            runner.Start();
            if (i % 2 == 0)
                while (runner.Active) runner.Respond(runner.DurableInfo.PresentationId, new("local"));
            else runner.Detach();
        }
    }

    internal static void Collect() { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
}
