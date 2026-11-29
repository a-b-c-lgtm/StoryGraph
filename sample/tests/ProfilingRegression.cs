using Godot;
using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using SignalHouseSample;
using StoryGraphKit;
using StoryGraphKit.Diagnostics;

namespace StoryGraphSdkTests;

public static class ProfilingRegression
{
    public static async Task Run(Node owner, Action<bool,string> check)
    {
        string logfile = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".jsonl");
        using (var profile = StoryProfiler.Start("test", logfile))
        {
            var graph = StoryPerformance.Graph(4);
            var first = StoryPerformance.Runner(graph, new(), "first");
            var second = StoryPerformance.Runner(graph, new(), "second");
            first.Start(); second.Start(); second.Detach();
            var snapshot = profile.Sample();
            check(snapshot.AuthoredGraphs == 1 && snapshot.ExecutionCopies == 1
                && snapshot.WaitingForPresentation == 1 && snapshot.TerminalRetained == 1,
                "Profiler counts a shared snapshot once across active and retained runners");
            var overlay = new StoryProfileOverlay { AutoSample = false, Profiler = profile };
            owner.AddChild(overlay);
            overlay.Display(snapshot);
            check(overlay.GetChild<PanelContainer>(0).GetChild<Label>(0).Text.Contains("copies 1"), "Overlay consumes collector snapshot");
            overlay.QueueFree();
            var retired = CreateRetiredRunner(graph);
            StoryPerformance.Collect();
            check(!retired.TryGetTarget(out _) && profile.Sample().ExecutionCopies == 1,
                "Profiling does not keep a dropped runner or execution snapshot alive");
            GC.KeepAlive(first);
            GC.KeepAlive(second);
        }
        var records = File.ReadLines(logfile).Select(line => System.Text.Json.JsonDocument.Parse(line)).ToArray();
        try
        {
            check(records.Any(r => r.RootElement.GetProperty("Phase").GetString() == "host persistence") &&
                records.Any(r => r.RootElement.GetProperty("Kind").GetString() == "sample" &&
                    r.RootElement.GetProperty("Snapshot").GetProperty("ExecutionCopies").GetInt32() == 1),
                "File log contains versioned timing and the same copy count as the overlay");
        }
        finally { foreach (var record in records) record.Dispose(); File.Delete(logfile); }
        var args = OS.GetCmdlineUserArgs();
        int captureAt = Array.IndexOf(args, "--harbor-guide-capture");
        string? capture = captureAt < 0 ? null : args[captureAt + 1];
        if (capture != null) Directory.CreateDirectory(capture);
        foreach (bool direct in new[] { false, true })
        {
            string save = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
            HarborCampaign Load()
            {
                var demo = GD.Load<PackedScene>("res://scenes/HarborTutorial/Campaign.tscn").Instantiate<HarborCampaign>();
                demo.DirectReferences = direct; demo.SavePath = save;
                owner.AddChild(demo);
                return demo;
            }
            async Task Local(HarborCampaign demo, string trigger)
            {
                var task = demo.PlayLocal(trigger);
                await demo.LocalSession.Runner.Advance();
                check(demo.LocalSession.Runner.DurableExecution?.Execution.Outcome == "done" && task.IsCompleted,
                    "Harbor " + trigger + " runs its whole scene graph");
                await task;
            }
            string variant = direct ? "direct" : "streamed";
            using var captureProfile = capture == null ? null : StoryProfiler.Start("tutorial", Path.Combine(capture, variant + ".jsonl"));
            var demo = Load();
            var initial = captureProfile?.Sample();
            if (initial != null)
                check(initial.ExecutionCopies == (direct ? 3 : 1), "Campaign startup snapshot matches loading strategy");
            if (direct) demo.Acknowledge(); else await Local(demo, "Chapter");
            demo.Travel();
            if (direct) demo.Acknowledge(); else await Local(demo, "Chapter");
            await Local(demo, "Talk");
            check(demo.Host.Runner.Execution.Current.Id == "repair", "Optional lighthouse dialogue leaves the campaign waiting for repair");
            if (captureProfile != null)
            {
                var snapshot = captureProfile.Sample();
                if (DisplayServer.GetName() != "headless")
                {
                    var display = new StoryProfileOverlay { AutoSample = false, Offset = new(740, 302) };
                    demo.AddChild(display);
                    display.Display(snapshot);
                    await owner.ToSignal(owner.GetTree(), SceneTree.SignalName.ProcessFrame);
                    RenderingServer.ForceDraw();
                    using var image = owner.GetViewport().GetTexture().GetImage();
                    if (image.SavePng(Path.Combine(capture!, variant + ".png")) != Error.Ok)
                        throw new IOException("Could not save tutorial capture.");
                    display.QueueFree();
                }
            }
            demo.QueueFree();
            await owner.ToSignal(owner.GetTree(), SceneTree.SignalName.ProcessFrame);
            demo = Load();
            check(demo.Store.Location == "Lighthouse" && demo.Host.Runner.Execution.Current.Id == "repair", "Campaign restores its location and pending repair");
            demo.Repair(); demo.Travel(); demo.Acknowledge();
            check(demo.Store.Rewards == 1 && demo.Host.Runner.DurableInfo.IsTerminal, "Returning to harbor finishes the campaign with one reward");
            demo.QueueFree();
            await owner.ToSignal(owner.GetTree(), SceneTree.SignalName.ProcessFrame);
            demo = Load();
            check(demo.Store.Rewards == 1 && demo.Host.Runner.DurableInfo.IsTerminal, "Campaign restart leaves the reward unchanged");
            demo.QueueFree();
            await owner.ToSignal(owner.GetTree(), SceneTree.SignalName.ProcessFrame);
            File.Delete(save);
            captureProfile?.Sample();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference<StoryDurableRunner> CreateRetiredRunner(StoryGraph graph)
    {
        var runner = StoryPerformance.Runner(graph, new(), "retired");
        runner.Start();
        runner.Detach();
        return new(runner);
    }
}
