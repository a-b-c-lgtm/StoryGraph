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
using System.Threading;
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
            "preparation-off" or "preparation-on" or "preparation-view" or "preparation-staged" or "preparation-targeted" =>
                await Preparation(owner, mode, count),
            "entry-off" or "entry-background" or "entry-background-control" or "entry-warmed" or "entry-warmed-index" or "entry-targeted" =>
                await Preparation(owner, mode, count),
            "view-cold-eager" or "view-cold-deferred" or "view-warm-eager" or "view-warm-deferred" or
                "view-graph-only-eager" or "view-graph-only-deferred" => await Preparation(owner, mode, count),
            "activation-breakdown" or "activation-breakdown-control" or "activation-opt-baseline" or
                "activation-opt-warmup" or "activation-opt-certificates" or "activation-opt-combined" =>
                await Preparation(owner, mode, count, size),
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

    internal static async Task VerifyPreparation(Node owner, Action<bool, string> check)
    {
        using var profile = StoryProfiler.Start("preparation-regression");
        var root = new Node();
        owner.AddChild(root);
        double headroom = 0;
        var queue = new StoryPreparationQueue { AvailableFrameBudget = () => headroom, MaxReadyGraphs = 1 };
        var first = StoryPerformance.Graph(24, identity: "first");
        var second = StoryPerformance.Graph(16, identity: "second");
        var trigger = new StoryTrigger { Definition = new() { Graph = first } };
        root.AddChild(queue);
        root.AddChild(trigger);
        check(queue.PendingCount == 1, "An opted-in scene automatically registers trigger graph references");
        queue.Register(first);
        queue.Register(second);
        queue.Prioritize(second);
        await Frame(owner);
        check(queue.PendingCount == 2 && queue.ReadyCount == 0 && queue.PeakFrameMilliseconds == 0,
            "Scene registration deduplicates graphs and waits for host headroom");

        headroom = 0.0001;
        for (int frame = 0; !queue.IsPrepared(second) && frame < 4000; frame++) queue._Process(0);
        check(queue.IsPrepared(second) && !queue.IsPrepared(first) && queue.PendingCount == 1,
            "A proximity hint raises an existing graph above automatic work");
        using var cancellation = new CancellationTokenSource();
        var waiting = queue.PrepareForActivation(first, cancellation.Token);
        cancellation.Cancel();
        try { await waiting; throw new InvalidOperationException("Expected a cancelled preparation waiter."); }
        catch (OperationCanceledException) { }
        check(queue.WaitingActivations == 1 && queue.PendingCount == 1,
            "Cancelling activation leaves shared preparation queued");

        var host = new StoryPerformance.Host();
        var runner = StoryPerformance.Runner(second, host);
        runner.Start();
        check(profile.Sample().Timings.ContainsKey("snapshot reuse") && host.Saved?.Presentation != null,
            "An activation reuses prepared execution data and independently commits its presentation");

        headroom = 1;
        for (int frame = 0; !queue.IsPrepared(first) && frame < 500; frame++) queue._Process(0);
        check(queue.IsPrepared(first) && !queue.IsPrepared(second) && queue.ReadyCount == 1,
            "Preparation caps retained snapshots and evicts the least recently used graph");

        var prepared = StoryPerformance.Runner(first, new());
        first.Beats[1].Text = "Updated before activation.";
        var afterEdit = StoryPerformance.Runner(first, new());
        afterEdit.Start();
        check(!ReferenceEquals(prepared.Execution.ProfileSnapshot, afterEdit.Execution.ProfileSnapshot) &&
            afterEdit.Presentation?.Text == "Updated before activation.",
            "A changed live revision cannot reuse a stale prepared snapshot");
        queue.Invalidate(first);
        check(!queue.IsPrepared(first), "Explicit invalidation releases a prepared snapshot");
        headroom = 0;
        queue.Register(first);
        var exiting = queue.PrepareForActivation(first, CancellationToken.None);
        root.QueueFree();
        await Frame(owner);
        await Frame(owner);
        await exiting;
        check(!GodotObject.IsInstanceValid(root), "Scene exit releases queued work and completes its waiters");
    }

    static async Task<object> Preparation(Node owner, string mode, int walkingFrames, int warmStarts = 0)
    {
        bool directView = mode == "preparation-view";
        bool viewExperiment = mode.StartsWith("view-", StringComparison.Ordinal);
        bool entryProfile = viewExperiment || mode.StartsWith("entry-", StringComparison.Ordinal);
        bool deferView = viewExperiment && mode.EndsWith("-deferred", StringComparison.Ordinal);
        bool graphOnlyHint = mode.StartsWith("view-graph-only-", StringComparison.Ordinal);
        bool enabled = mode is not ("preparation-off" or "entry-off");
        bool compareOptimization = mode.StartsWith("activation-opt-", StringComparison.Ordinal);
        if (compareOptimization)
            ProjectSettings.SetSetting("story_graph/validation/use_exported_structure",
                mode is "activation-opt-certificates" or "activation-opt-combined");
        double warmupMs = 0;
        if (mode is "activation-opt-warmup" or "activation-opt-combined" or "entry-warmed" or "entry-warmed-index" or
            "view-warm-eager" or "view-warm-deferred" or "view-graph-only-eager" or "view-graph-only-deferred")
        {
            long begin = Stopwatch.GetTimestamp();
            await StoryWarmup.PrepareAsync(owner.GetTree());
            warmupMs = Ms(begin, Stopwatch.GetTimestamp());
        }
        double indexWarmupMs = 0;
        if (mode == "entry-warmed-index" && OS.HasFeature("template"))
        {
            // Prime the reader using a different room's index from the first graph queued below.
            const int probeRoom = 1;
            long begin = Stopwatch.GetTimestamp();
            string path = RoomGraph(probeRoom);
            var text = StoryResourceCheckpointBindings.ReadExportedRevisionIndex(path);
            Require(text != null && StoryExportedRevisions.DecodeEntry(text, path, out _) != null,
                "The index reader warm-up requires a baked revision index.");
            indexWarmupMs = Ms(begin, Stopwatch.GetTimestamp());
        }
        using var profile = StoryProfiler.Start("scene-preparation");
        var before = profile.Sample();
        var root = new Node();
        bool targeted = viewExperiment || mode is "preparation-targeted" or "entry-targeted";
        var queue = enabled ? new StoryPreparationQueue
        {
            FrameBudgetMs = 1,
            RegisterSceneGraphs = !targeted,
            StageActivation = mode is "preparation-targeted" or "preparation-staged",
        } : null;
        var triggers = new List<StoryTrigger>();
        var packedScenes = new List<PackedScene>();
        var viewTrace = entryProfile ? new StoryActivationTrace() : null;
        if (entryProfile)
        {
            // Warm the measurement code without touching the scene-loading path.
            var recorder = new StoryActivationTrace();
            recorder.Start(Stopwatch.GetTimestamp());
            using (StoryActivationTrace.Enter("recorder warm-up")) { }
            recorder.Stop(Stopwatch.GetTimestamp());
            await Frame(owner);
        }

        var samples = new Dictionary<(ulong Frame, StoryExecution.PreparationPhase Phase), (long Sum, long Peak, int Count)>();
        var queueFrames = new Dictionary<ulong, double>();
        if (entryProfile && queue != null)
        {
            queue.MeasureFrame = (frame, elapsed) => queueFrames[frame] = elapsed;
            if (mode != "entry-background-control")
                queue.MeasureStep = (frame, phase, ticks) =>
                {
                    var key = (frame, phase);
                    var previous = samples.GetValueOrDefault(key);
                    samples[key] = (previous.Sum + ticks, Math.Max(previous.Peak, ticks), previous.Count + 1);
                };
        }

        long loadStart = Stopwatch.GetTimestamp();
        for (int i = 0; i < 3; i++) packedScenes.Add(GD.Load<PackedScene>(RoomScene(i)));
        long roomsLoaded = Stopwatch.GetTimestamp();
        var view = GD.Load<PackedScene>("res://addons/story_graph/runtime/Dialogue.tscn");
        long viewLoaded = Stopwatch.GetTimestamp();
        await Frame(owner);
        double loadFrameMs = Ms(loadStart, Stopwatch.GetTimestamp());
        long enteredAt = Stopwatch.GetTimestamp();
        viewTrace?.Start(enteredAt);
        var movement = new ColorRect { Size = new Vector2(6, 6), MouseFilter = Control.MouseFilterEnum.Ignore };
        using (StoryActivationTrace.Enter("mount fixture root"))
        {
            owner.AddChild(root);
            root.AddChild(movement);
        }
        // Add the queue last so the fixture exercises registration across sibling order.
        foreach (var packed in packedScenes)
        {
            Node room;
            using (StoryActivationTrace.Enter("instantiate room scene")) room = packed.Instantiate();
            StoryTrigger trigger;
            using (StoryActivationTrace.Enter("resolve trigger and assign view"))
            {
                trigger = room.GetNode<StoryTrigger>("Trigger");
                trigger.Session!.ConversationScene = view;
                trigger.Session.DeferDialogueView = deferView;
            }
            using (StoryActivationTrace.Enter("add room to tree")) root.AddChild(room);
            triggers.Add(trigger);
        }
        if (queue != null)
        {
            using var timing = StoryActivationTrace.Enter("attach queue and register graphs");
            root.AddChild(queue);
            // Runtime-composed scenes register existing triggers explicitly. In
            // an authored scene, the queue enters before trigger ready callbacks.
            if (queue.RegisterSceneGraphs)
                foreach (var trigger in triggers) queue.Register(trigger.Definition!.Graph!);
        }
        long mountedAt = Stopwatch.GetTimestamp();
        double mountMs = Ms(enteredAt, mountedAt);
        var mountPhases = viewTrace?.Stop(mountedAt);
        int? viewsAtMount = viewExperiment ? triggers.Count(trigger => trigger.Session!.View != null) : null;
        await Frame(owner);
        double entryFrameMs = Ms(enteredAt, Stopwatch.GetTimestamp());
        double walkingWorst = 0;
        var walking = new List<(ulong Frame, double Ms, double QueueMs)>();
        var selected = triggers[2];
        var selectedGraph = selected.Definition!.Graph!;
        int? framesUntilReady = null;
        int? framesUntilView = viewsAtMount is > 0 ? 0 : null;
        double? viewFrameMs = null;
        double? viewQueueMs = null;
        for (int frame = 0; frame < walkingFrames; frame++)
        {
            long start = Stopwatch.GetTimestamp();
            ulong processFrame = Engine.GetProcessFrames();
            if (frame == 2)
            {
                if (graphOnlyHint) queue!.Prioritize(selectedGraph);
                else selected.PrioritizePreparation();
            }
            movement.Position = new Vector2(frame % 2, 0);
            await Frame(owner);
            double elapsed = Ms(start, Stopwatch.GetTimestamp());
            walkingWorst = Math.Max(walkingWorst, elapsed);
            if (entryProfile)
            {
                walking.Add((processFrame, elapsed, queueFrames.GetValueOrDefault(processFrame)));
                if (framesUntilReady == null && queue?.IsPrepared(selectedGraph) == true) framesUntilReady = frame + 1;
                if (viewExperiment && framesUntilView == null && selected.Session!.View != null)
                {
                    framesUntilView = frame + 1;
                    viewFrameMs = elapsed;
                    viewQueueMs = queueFrames.GetValueOrDefault(processFrame);
                }
            }
        }
        bool preparedAtActivation = queue?.IsPrepared(selectedGraph) == true;
        bool interactionPreparedAtActivation = selected.IsInteractionPrepared;
        var session = selected.Session!;
        var viewBeforeActivation = session.View;
        int? viewsBeforeActivation = viewExperiment ? triggers.Count(trigger => trigger.Session!.View != null) : null;
        var beforeActivation = viewExperiment ? profile.Sample() : before;
        if (viewExperiment)
        {
            Require(session.Execution == null && session.Runner.Line == null && viewBeforeActivation?.Visible != true,
                "View preparation must not start the story or show the view.");
            Require(viewsAtMount == (deferView ? 0 : 3), "Unexpected view count at scene mount.");
            if (walkingFrames >= 45)
            {
                Require(preparedAtActivation, "The graph must be ready before timing activation.");
                Require(viewsBeforeActivation == (deferView ? graphOnlyHint ? 0 : 1 : 3),
                    "Unexpected number of views prepared before activation.");
                if (!graphOnlyHint)
                    Require(interactionPreparedAtActivation, "The actual interaction must be ready before input.");
            }
        }
        var beat = selectedGraph.Beats[1];
        if (warmStarts > 0)
        {
            // Warm the recorder itself before measuring the first story.
            var exercise = new StoryActivationTrace();
            exercise.Start(Stopwatch.GetTimestamp());
            using (StoryActivationTrace.Enter("trace warm-up"))
            using (StoryProfiler.Measure("trace warm-up")) { }
            exercise.Stop(Stopwatch.GetTimestamp());
        }
        try
        {
            var results = new List<object>(warmStarts + 1);
            for (int iteration = 0; iteration <= warmStarts; iteration++)
            {
                if (iteration > 0)
                {
                    await Frame(owner);
                    before = profile.Sample();
                }
                results.Add(await MeasureActivation(iteration));
            }
            return results;
        }
        finally
        {
            root.QueueFree();
            GC.KeepAlive(packedScenes);
        }

        async Task<object> MeasureActivation(int iteration)
        {
            long line = 0, draw = 0, activation = 0, previousFrame = 0;
            ulong activationFrame = 0, lineFrame = 0, drawFrame = 0;
            double activationWorst = 0;
            int activationFramesOverBudget = 0, observationFramesOverBudget = 0;
            const int observationFrames = 9;
            double observationWorst = 0;
            bool rendered = DisplayServer.GetName() != "headless";
            void Line()
            {
                if (line != 0) return;
                line = Stopwatch.GetTimestamp();
                lineFrame = Engine.GetProcessFrames();
            }
            void Draw()
            {
                if (line == 0 || draw != 0) return;
                draw = Stopwatch.GetTimestamp();
                drawFrame = Engine.GetProcessFrames();
            }
            if (rendered) RenderingServer.Singleton.FramePostDraw += Draw;
            session.LineShown += Line;
            try
            {
                activationFrame = Engine.GetProcessFrames();
                var trace = mode == "activation-breakdown" ? new StoryActivationTrace() : null;
                activation = previousFrame = Stopwatch.GetTimestamp();
                trace?.Start(activation);
                Task<bool>? run = null;
                if (directView)
                {
                    using (StoryProfiler.Measure("dialogue view"))
                        session.View!.Present(new StoryLine { Character = beat.Character!.Id, Speaker = beat.Character, Text = beat.Text });
                    Line();
                }
                else
                {
                    using (StoryActivationTrace.Enter("trigger dispatch and orchestration"))
                        run = selected.Run();
                }
                long returnedAt = Stopwatch.GetTimestamp();
                double synchronousActivationMs = (returnedAt - activation) * (1000.0 / Stopwatch.Frequency);
                var exclusive = trace?.Stop(returnedAt);
                if (trace != null)
                {
                    Require(line != 0 && Engine.GetProcessFrames() == activationFrame,
                        "The activation breakdown must only capture synchronous presentation.");
                    Require(Math.Abs(exclusive!.Values.Sum() - synchronousActivationMs) < 0.000001,
                        "The exclusive startup phases do not account for the complete activation.");
                }
                int frameLimit = rendered ? 300 : 900;
                for (int frame = 0; frame < frameLimit && !(line == 0 && run?.IsCompleted == true); frame++)
                {
                    bool waitingForPresentation = activationWorst == 0 || line == 0 || rendered && draw == 0;
                    if (!waitingForPresentation && frame >= observationFrames) break;
                    movement.Position = new Vector2(frame % 2 + 3, 0);
                    await Frame(owner);
                    long now = Stopwatch.GetTimestamp();
                    double interval = Ms(previousFrame, now);
                    if (waitingForPresentation)
                    {
                        activationWorst = Math.Max(activationWorst, interval);
                        if (interval > 1000.0 / 60) activationFramesOverBudget++;
                    }
                    if (frame < observationFrames)
                    {
                        observationWorst = Math.Max(observationWorst, interval);
                        if (interval > 1000.0 / 60) observationFramesOverBudget++;
                    }
                    previousFrame = now;
                }
                if (line == 0 && run?.IsFaulted == true) await run;
                Require(line != 0 && session.View?.Visible == true && !session.Faulted,
                    $"Prepared scene did not present the first line. Ready={queue?.ReadyCount}, " +
                    $"pending={queue?.PendingCount}, errors={queue?.LastPreparationError}, " +
                    $"completed={run?.IsCompleted}, line={line != 0}.");
                Require(!rendered || draw != 0, "The preparation fixture presented a line but did not draw it.");
                var after = profile.Sample();
                var result = new
                {
                    scene_mount_ms = mountMs, scene_entry_frame_ms = entryFrameMs,
                    loading_warmup_ms = compareOptimization || entryProfile ? (double?)warmupMs : null,
                    loading_index_probe_ms = entryProfile ? (double?)indexWarmupMs : null,
                    room_load_ms = entryProfile ? (double?)Ms(loadStart, roomsLoaded) : null,
                    view_load_ms = entryProfile ? (double?)Ms(roomsLoaded, viewLoaded) : null,
                    load_frame_ms = entryProfile ? (double?)loadFrameMs : null,
                    walking_frames_until_selected_graph_ready = framesUntilReady,
                    views_at_mount = viewsAtMount,
                    views_before_activation = viewsBeforeActivation,
                    views_after_activation = viewExperiment ? (int?)triggers.Count(trigger => trigger.Session!.View != null) : null,
                    frames_until_selected_view_ready = framesUntilView,
                    view_preparation_frame_ms = viewFrameMs,
                    view_preparation_queue_ms = viewQueueMs,
                    view_preparation_ms = viewExperiment ? (double?)Phase(before, beforeActivation, "prepare dialogue view") : null,
                    view_creation_during_activation_ms = viewExperiment
                        ? (double?)Phase(beforeActivation, after, "instantiate dialogue view") : null,
                    walking_frames_with_queue_over_budget = entryProfile
                        ? (int?)walking.Count(frame => frame.QueueMs > 1) : null,
                    exported_structure_reuses = compareOptimization
                        ? (long?)PhaseCount(before, after, "exported structural validation reuse") : null,
                    walking_worst_frame_ms = walkingWorst, activation_worst_frame_ms = activationWorst,
                    activation_to_line_ms = Ms(activation, line),
                    activation_to_draw_ms = rendered ? (double?)Ms(activation, draw) : null,
                    queue_operations = PhaseCount(before, after, "preparation queue"),
                    queue_ms = Phase(before, after, "preparation queue"),
                    preparation_total_ms = Phase(before, after, "preparation slice"),
                    preparation_peak_ms = queue?.PeakFrameMilliseconds ?? 0,
                    preparation_over_budget_frames = queue?.OverBudgetFrames ?? 0,
                    execution_preparation_ms = Phase(before, after, "execution preparation"),
                    synchronous_activation_ms = synchronousActivationMs,
                    owner_slice_peak_ms = Math.Max(synchronousActivationMs, after.Timings.GetValueOrDefault("activation slice")?.PeakMs ?? 0),
                    activation_frames_over_budget = activationFramesOverBudget,
                    observation_worst_frame_ms = observationWorst,
                    observation_frames_over_budget = observationFramesOverBudget,
                    owner_slice_count = PhaseCount(before, after, "activation slice"),
                    frames_to_line = (long)lineFrame - (long)activationFrame,
                    frames_to_draw = rendered ? (long?)((long)drawFrame - (long)activationFrame) : null,
                    structural_ms = Phase(before, after, "structural validation"),
                    structural_scans = PhaseCount(before, after, "structural validation"),
                    early_bindings_ms = Phase(before, after, "early scene bindings"),
                    preflight_ms = Phase(before, after, "preflight"),
                    provider_collection_ms = Phase(before, after, "provider collection"),
                    scene_provider_ms = Phase(before, after, "scene provider validation"),
                    durable_binding_ms = Phase(before, after, "durable resource bindings"),
                    durable_validation_ms = Phase(before, after, "durable validation"),
                    durable_start_ms = Phase(before, after, "first durable segment"),
                    staged_interpreter_ms = Phase(before, after, "staged interpreter start"),
                    staged_presentation_ms = Phase(before, after, "staged presentation setup"),
                    checkpoint_encoding_ms = Phase(before, after, "checkpoint encoding"),
                    host_commit_ms = Phase(before, after, "host persistence"),
                    interpreter_ms = Phase(before, after, "interpreter"),
                    dialogue_view_ms = Phase(before, after, "dialogue view"),
                    prepared_at_activation = preparedAtActivation ? 1 : 0,
                    interaction_prepared_at_activation = interactionPreparedAtActivation ? 1 : 0,
                    reused_interaction = PhaseCount(before, after, "interaction preparation reuse"),
                    reused_snapshot = PhaseCount(before, after, "snapshot reuse"),
                    wait_for_preparation = queue?.WaitingActivations ?? 0,
                    preparation_failed = queue?.FailedPreparations ?? 0,
                    ready_graphs = queue?.ReadyCount ?? 0,
                };
                if (queue != null && !directView) Require(queue.FailedPreparations == 0 && result.reused_snapshot == 1,
                    "The budgeted fixture did not consume a prepared snapshot.");
                if (targeted) Require(result.ready_graphs == 1, "Targeted preparation readied an unrequested graph.");
                if (viewExperiment && viewBeforeActivation != null)
                    Require(ReferenceEquals(viewBeforeActivation, session.View), "Activation recreated the prepared view.");
                if (compareOptimization && OS.HasFeature("template"))
                {
                    bool useCertificates = mode is "activation-opt-certificates" or "activation-opt-combined";
                    Require(useCertificates ? result.structural_scans == 0 && result.exported_structure_reuses > 0
                        : result.structural_scans > 0 && result.exported_structure_reuses == 0,
                        "The benchmark did not use the requested structural validation path.");
                }
                if (run != null)
                {
                    await session.Runner.Advance();
                    Require(!run.IsCompleted && session.Runner.Line != null, "The larger graph did not reach its second line.");
                    await session.Runner.Advance();
                    Require(run.IsCompleted && await run, "The selected graph did not finish.");
                }
                if (entryProfile)
                    return new
                    {
                        metrics = result,
                        mount_phase_ms = mountPhases,
                        walking = walking.Select(frame => new
                        {
                            process_frame = frame.Frame, elapsed_ms = frame.Ms, queue_ms = frame.QueueMs,
                        }),
                        preparation_phases = samples.Select(pair => new
                        {
                            process_frame = pair.Key.Frame, phase = pair.Key.Phase.ToString(),
                            total_ms = pair.Value.Sum * (1000.0 / Stopwatch.Frequency),
                            peak_step_ms = pair.Value.Peak * (1000.0 / Stopwatch.Frequency),
                            count = pair.Value.Count,
                        }),
                    };
                if (warmStarts == 0) return result;
                return new
                {
                    iteration,
                    temperature = iteration == 0 ? "cold" : "warm",
                    metrics = result,
                    exclusive_phase_ms = exclusive,
                    accounting_delta_ms = exclusive == null ? (double?)null :
                        synchronousActivationMs - exclusive.Values.Sum(),
                };
            }
            finally
            {
                session.LineShown -= Line;
                if (rendered) RenderingServer.Singleton.FramePostDraw -= Draw;
            }
        }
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

    internal sealed class WakeHost : IStoryDurableHost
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
