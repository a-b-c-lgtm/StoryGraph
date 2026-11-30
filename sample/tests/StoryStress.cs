using Godot;
using SignalHouseSample;
using StoryGraphKit;
using StoryGraphKit.Diagnostics;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Tasks;

namespace StoryGraphSdkTests;

internal static class StoryStress
{
    const string Rooms = "res://tests/stress_rooms/";
    const string Gate = "Stress.WaitForSignal";
    const string Effect = "Stress.ApplyEffect";

    internal static async Task Run(Node owner, string[] args)
    {
        var (mode, output, size, count) = (args[0], args[1], int.Parse(args[2]), int.Parse(args[3]));
        object result = mode switch
        {
            "dialogue" or "cutscene" => await Startup(owner, mode, count, profile: true),
            "dialogue-prewarmed" or "cutscene-prewarmed" =>
                await Startup(owner, mode.Split('-')[0], count, profile: true, prewarm: true),
            "dialogue-unprofiled" or "cutscene-unprofiled" =>
                await Startup(owner, mode.Split('-')[0], count, profile: false),
            "direct" or "on-demand" => await Campaign(owner, mode, size, count),
            "timer" or "event" => await Wake(owner, mode, size, count),
            _ => throw new ArgumentException("Unknown stress workload: " + mode),
        };
        File.WriteAllText(output, JsonSerializer.Serialize(new
        {
            mode, size, count, exported = OS.HasFeature("template"),
            rendered = DisplayServer.GetName() != "headless", result,
        }, new JsonSerializerOptions { WriteIndented = true }));
    }

    static async Task Frame(Node owner) =>
        await owner.ToSignal(owner.GetTree(), SceneTree.SignalName.ProcessFrame);

    static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    static double Ms(long start, long end) => Stopwatch.GetElapsedTime(start, end).TotalMilliseconds;
    static double Phase(StoryProfileSnapshot before, StoryProfileSnapshot after, string key) =>
        (after.Timings.GetValueOrDefault(key)?.TotalMs ?? 0) -
        (before.Timings.GetValueOrDefault(key)?.TotalMs ?? 0);

    static long PhaseCount(StoryProfileSnapshot before, StoryProfileSnapshot after, string key) =>
        (after.Timings.GetValueOrDefault(key)?.Count ?? 0) -
        (before.Timings.GetValueOrDefault(key)?.Count ?? 0);

    static async Task<object> Startup(Node owner, string mode, int count, bool profile, bool prewarm = false)
    {
        string path = mode == "dialogue" ? "res://scenes/BasicDialogue.tscn" : "res://scenes/SignalHouse.tscn";
        bool rendered = DisplayServer.GetName() != "headless";
        using var profiler = profile ? StoryProfiler.Start("scene-startup") : null;
        var rows = new List<object>();
        PackedScene? warmScene = null;
        for (int iteration = 0; iteration <= count; iteration++)
        {
            await Frame(owner);
            double prewarmMs = 0;
            if (iteration == 0)
            {
                Require(!StoryCommandRegistry.IsPrepared, "The command registry initialized before the startup probe.");
                if (prewarm)
                {
                    long started = Stopwatch.GetTimestamp();
                    _ = StoryCommandRegistry.Commands.Count;
                    prewarmMs = Ms(started, Stopwatch.GetTimestamp());
                    Require(StoryCommandRegistry.IsPrepared, "The command registry did not initialize.");
                }
            }
            await Frame(owner);
            long loadStarted = Stopwatch.GetTimestamp();
            var packed = GD.Load<PackedScene>(path);
            double loadMs = Ms(loadStarted, Stopwatch.GetTimestamp());
            if (iteration == 0) warmScene = packed;
            else Require(ReferenceEquals(warmScene, packed), "Warm startup lost the cached authored scene.");
            rows.Add(await StartScene(owner, packed, mode, rendered, profiler, iteration, loadMs, prewarmMs,
                StoryCommandRegistry.IsPrepared));
            await Frame(owner);
        }
        GC.KeepAlive(warmScene);
        return rows;
    }

    static async Task<object> StartScene(Node owner, PackedScene packed, string mode, bool rendered,
        StoryProfiler? profile, int iteration, double loadMs, double prewarmMs, bool registryAfterLoad)
    {
        long mountStarted = Stopwatch.GetTimestamp();
        var scene = packed.Instantiate();
        if (scene is SignalHouse signal)
        {
            // Fresh world state keeps cold and warm cutscenes on the same branch.
            signal.Session!.PersistentState = new() { Catalog = signal.Conversation!.Definition!.Graph!.Catalog };
        }
        owner.AddChild(scene);
        double mountMs = Ms(mountStarted, Stopwatch.GetTimestamp());
        var session = scene is BasicDialogue basic ? basic.Session : ((SignalHouse)scene).Session!;
        await Frame(owner);
        await Frame(owner);
        var before = profile?.Sample();
        long ready = 0, presented = 0, drawn = 0;
        long previousFrame = Stopwatch.GetTimestamp();
        double worst = 0;
        ulong firstFrame = Engine.GetProcessFrames();
        void OnFrame()
        {
            long now = Stopwatch.GetTimestamp();
            worst = Math.Max(worst, Ms(previousFrame, now));
            previousFrame = now;
        }
        void OnDurable(StoryDurableChange change)
        {
            if (ready == 0 && !string.IsNullOrEmpty(change.Info.PresentationId))
                ready = Stopwatch.GetTimestamp();
        }
        void OnLine() { if (presented == 0) presented = Stopwatch.GetTimestamp(); }
        void OnDraw() { if (presented != 0 && drawn == 0) drawn = Stopwatch.GetTimestamp(); }
        if (rendered) RenderingServer.Singleton.FramePostDraw += OnDraw;
        owner.GetTree().ProcessFrame += OnFrame;
        session.DurableChanged += OnDurable;
        session.LineShown += OnLine;
        bool registryBeforeActivation = StoryCommandRegistry.IsPrepared;
        long activation = Stopwatch.GetTimestamp();
        Task<bool> run;
        try
        {
            run = scene is BasicDialogue shortScene ? shortScene.Talk() : ((SignalHouse)scene).Conversation!.Run();
            for (int frames = 0; presented == 0 && frames < 180 && !run.IsCompleted; frames++) await Frame(owner);
            Require(presented != 0 && ready != 0 && session.View?.Visible == true && !session.Faulted,
                $"{mode} start {iteration}: the scene failed to present its first line.");
            if (rendered)
            {
                for (int frames = 0; drawn == 0 && frames < 180; frames++) await Frame(owner);
                Require(drawn != 0, $"{mode} start {iteration}: the window did not draw a frame after presentation.");
            }
            await Frame(owner);
            OnFrame();
        }
        finally
        {
            if (rendered) RenderingServer.Singleton.FramePostDraw -= OnDraw;
            owner.GetTree().ProcessFrame -= OnFrame;
            session.DurableChanged -= OnDurable;
            session.LineShown -= OnLine;
        }

        bool registryAfterPresentation = StoryCommandRegistry.IsPrepared;
        var after = profile?.Sample();
        ulong framesSampled = Engine.GetProcessFrames() - firstFrame;

        await session.Runner.Advance();
        double? boundResponseMs = null;
        if (scene is SignalHouse)
        {
            long response = Stopwatch.GetTimestamp();
            var selection = session.Runner.SelectResponse(0);
            for (int i = 0; !selection.IsCompleted && i < 180; i++) await Frame(owner);
            Require(selection.IsCompleted && await selection, $"Cutscene start {iteration}: no response completion.");
            for (int i = 0; session.Runner.Line == null && !run.IsCompleted && i < 180; i++) await Frame(owner);
            Require(scene.GetNode<CanvasItem>("Tower/Beacon").Visible && session.Runner.Line != null,
                "Cutscene did not run its bound scene effect and present the next line.");
            boundResponseMs = Ms(response, Stopwatch.GetTimestamp());
        }
        await session.Runner.Advance();
        Require(run.IsCompleted && await run, "Scene story failed to finish.");
        scene.QueueFree();

        return new
        {
            iteration, temperature = iteration == 0 ? "cold" : "warm", scene_load_ms = loadMs, scene_mount_ms = mountMs,
            registry_prewarm_ms = prewarmMs,
            registry_ready_after_load = registryAfterLoad ? 1 : 0,
            registry_ready_before_activation = registryBeforeActivation ? 1 : 0,
            registry_ready_after_presentation = registryAfterPresentation ? 1 : 0,
            load_mount_activation_to_draw_ms = drawn == 0 ? (double?)null : prewarmMs + loadMs + mountMs + Ms(activation, drawn),
            activation_to_presentation_ms = Ms(activation, presented),
            activation_to_draw_ms = drawn == 0 ? (double?)null : Ms(activation, drawn),
            presentation_setup_ms = Ms(ready, presented), worst_frame_interval_ms = worst,
            sampled_frames = framesSampled, bound_response_to_line_ms = boundResponseMs,
            early_graph_validation_ms = before == null ? (double?)null : Phase(before, after!, "early graph validation"),
            early_scene_bindings_ms = before == null ? (double?)null : Phase(before, after!, "early scene bindings"),
            baked_revision_lookup_ms = before == null ? (double?)null : Phase(before, after!, "baked revision lookup"),
            baked_revision_lookup_count = before == null ? (long?)null : PhaseCount(before, after!, "baked revision lookup"),
            live_revision_ms = before == null ? (double?)null : Phase(before, after!, "live revision calculation"),
            live_revision_count = before == null ? (long?)null : PhaseCount(before, after!, "live revision calculation"),
            preflight_ms = before == null ? (double?)null : Phase(before, after!, "preflight"),
            durable_validation_ms = before == null ? (double?)null : Phase(before, after!, "durable validation"),
            preparation_ms = before == null ? (double?)null : Phase(before, after!, "execution preparation"),
        };
    }

    static string RoomGraph(int index) => Rooms + $"room-{index:D3}.tres";
    static string RoomScene(int index) => Rooms + $"room-{index:D3}.tscn";

    static StoryDurableRunner StartCampaign(bool direct, int count)
    {
        var catalog = GD.Load<FactCatalog>("res://content/Harbor/Facts.tres");
        var graph = StoryPerformance.Graph(direct ? count + 3 : 3, catalog: catalog, identity: "stress campaign");
        if (direct)
            for (int index = 0; index < count; index++)
            {
                var beat = graph.Beats[index + 2];
                beat.Kind = StoryBeat.BeatKind.CallGraph;
                beat.CalledGraph = GD.Load<StoryGraph>(RoomGraph(index));
                graph.Links[index + 2].ResponseId = "done";
            }
        var host = new StoryPerformance.Host();
        var runner = new StoryDurableRunner(graph,
            new StoryResourceCheckpointBindings(resource => resource.ResourcePath.Length == 0 ? "campaign" : resource.ResourcePath),
            host, host, "stress-campaign", "campaign");
        runner.Start();
        return runner;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static async Task<WeakReference<Node>> VisitRoom(Node owner, int index)
    {
        var packed = GD.Load<PackedScene>(RoomScene(index));
        var room = packed.Instantiate();
        owner.AddChild(room);
        var trigger = room.GetNode<StoryTrigger>("Trigger");
        var run = trigger.Run();
        Require(trigger.Session!.DurableInfo.State == StoryExecution.ExecutionState.Dialogue, "Room did not present a dialogue.");
        await trigger.Session.Runner.Advance();
        Require(run.IsCompleted && await run, "Local story did not complete before leaving.");
        var lifetime = new WeakReference<Node>(room);
        room.QueueFree();
        // Keep the managed PackedScene wrapper alive through native instantiation
        // and the room's run without carrying it into the next residency sample.
        GC.KeepAlive(packed);
        return lifetime;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void ReleaseCampaign(ref StoryDurableRunner? campaign)
    {
        campaign!.Detach();
        campaign = null;
    }

    static async Task<object> Campaign(Node owner, string mode, int rooms, int visits)
    {
        using var profiler = StoryProfiler.Start("scene-transitions");
        using var process = Process.GetCurrentProcess();
        var memory = new List<object>();
        var transitions = new List<double>();
        var visited = new List<WeakReference<Node>>();
        bool direct = mode == "direct";
        async Task Sample(string phase, int index, int expectedCopies)
        {
            await Frame(owner);
            StoryPerformance.Collect();
            await Frame(owner);
            StoryPerformance.Collect();
            // Collect ends with another collection. Drain that finalizer batch
            // before the next room can acquire a shared cached resource.
            GC.WaitForPendingFinalizers();
            var metrics = profiler.Sample();
            int retained = visited.Count(item => item.TryGetTarget(out var target) && GodotObject.IsInstanceValid(target));
            Require(retained == 0, "A completed room was still in the tree at a residency sample.");
            Require(metrics.ExecutionCopies == expectedCopies, "Unexpected retained story execution after room teardown.");
            process.Refresh();
            memory.Add(new { phase, visits = index, retained_rooms = retained, authored_graphs = metrics.AuthoredGraphs,
                graph_copies = metrics.ExecutionCopies, cached_room_graphs = Enumerable.Range(0, rooms).Count(i => ResourceLoader.HasCached(RoomGraph(i))),
                managed_bytes = metrics.ManagedHeapBytes, rss_bytes = process.WorkingSet64,
                engine_bytes = metrics.EngineMemoryBytes, resources = metrics.EngineResources });
        }

        await Sample("baseline", 0, 0);
        StoryDurableRunner? campaign = StartCampaign(direct, rooms);
        int copies = direct ? rooms + 1 : 1;
        await Sample("campaign-start", 0, copies);
        for (int visit = 0; visit < visits; visit++)
        {
            long start = Stopwatch.GetTimestamp();
            visited.Add(await VisitRoom(owner, visit % rooms));
            transitions.Add(Ms(start, Stopwatch.GetTimestamp()));
            await Frame(owner);
            if (visit + 1 == visits || (visit + 1) % rooms == 0)
                await Sample("after-visits", visit + 1, copies);
        }
        Require(campaign.DurableInfo.State == StoryExecution.ExecutionState.Dialogue, "Campaign advanced during a local conversation.");
        ReleaseCampaign(ref campaign);
        await Sample("campaign-released", visits, 0);
        return new { transition_ms = transitions, samples = memory };
    }

    sealed class WakeHost : IStoryDurableHost
    {
        internal int Generation, Effects;
        internal double Clock;
        int _seenSignal;
        public string ClockDomain => "stress-clock";
        public double Now(string domain) => Clock;
        public bool Supports(string command) => command is Gate or Effect;
        public object? Query(StoryCall call, StoryParticipantContext context) => null;
        public void ConfigurePresentation(StoryPresentationRequest request) { }
        public StoryPresentationDecision Respond(StoryPresentationRequest request, StoryParticipantResponse response) => new(false, false);
        public void ReleasePresentation(string requestId) { }

        [StoryCallable(Gate)]
        public static void WaitForSignal() { }
        [StoryCallable(Effect)]
        public static void ApplyEffect() { }

        public StoryOperationResult Reconcile(StoryDurableOperation operation, StoryParticipantContext context)
        {
            if (operation.Command == Gate)
            {
                if (_seenSignal == Generation) return new(StoryOperationStatus.Suspended);
                _seenSignal = Generation;
            }
            else if (operation.Command == Effect) Effects++;
            else throw new InvalidOperationException("Unexpected stress operation.");
            return new(StoryOperationStatus.Completed);
        }
    }

    static async Task<object> Wake(Node owner, string mode, int count, int waves)
    {
        var graph = StoryPerformance.Graph(4, timer: mode == "timer");
        if (mode == "event")
        {
            graph.Beats[1].Kind = StoryBeat.BeatKind.Actions;
            graph.Beats[1].Actions.Add(new() { Kind = StoryAction.ActionKind.CallCommand, Call = new() { CommandId = Gate } });
        }
        graph.Beats[2].Kind = StoryBeat.BeatKind.Actions;
        graph.Beats[2].Actions.Add(new() { Kind = StoryAction.ActionKind.CallCommand, Call = new() { CommandId = Effect } });
        graph.Links[2].To = graph.Beats[1].Id;

        using var profiler = StoryProfiler.Start("quest-wake");
        var hosts = Enumerable.Range(0, count).Select(_ => new WakeHost()).ToArray();
        var stores = Enumerable.Range(0, count).Select(_ => new StoryPerformance.Host()).ToArray();
        var codec = StoryPerformance.Codec();
        var runners = Enumerable.Range(0, count).Select(i =>
            new StoryDurableRunner(graph, codec, stores[i], hosts[i], $"quest-{i}", "stress")).ToArray();
        foreach (var runner in runners) runner.Start();
        var rows = new List<object>();
        const int warmup = 3;
        for (int wave = 1; wave <= warmup + waves; wave++)
        {
            await Frame(owner);
            var before = profiler.Sample();
            int commits = stores.Sum(store => store.Commits);
            foreach (var host in hosts) { host.Generation = wave; host.Clock = wave * 10; }
            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            foreach (var runner in runners) runner.Resume();
            long end = Stopwatch.GetTimestamp();
            long bytes = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
            var after = profiler.Sample();
            int committed = stores.Sum(store => store.Commits) - commits;
            Require(hosts.All(host => host.Effects == wave) && after.WaitingForOperation == count &&
                after.ExecutionCopies == 1 && committed == count * (mode == "timer" ? 4 : 5),
                "Wake burst lost a quest, repeated an effect, or changed commit order.");
            if (wave > warmup)
                rows.Add(new { tick_ms = Ms(start, end), owner_allocated_bytes = bytes, commits = committed,
                    interpreter_ms = Phase(before, after, "interpreter"), host_operation_ms = Phase(before, after, "host operation"),
                    encoding_ms = Phase(before, after, "checkpoint encoding"), persistence_ms = Phase(before, after, "host persistence") });
        }
        foreach (var runner in runners) runner.Detach();
        return rows;
    }
}
