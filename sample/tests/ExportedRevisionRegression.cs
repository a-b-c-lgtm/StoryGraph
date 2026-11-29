using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using StoryGraphKit;

namespace StoryGraphSdkTests;

internal static class ExportedRevisionRegression
{
    // These fixtures are generated in the isolated sample before exporting.
    const string FixtureDirectory = "res://tests/";
    const string LargePath = FixtureDirectory + "ExportRevisionLarge.tres";
    const string EmbeddedPath = FixtureDirectory + "ExportRevisionEmbedded.tres";
    const string CampaignPath = "res://content/Harbor/CampaignDirect.tres";

    static StoryResourceCheckpointBindings Live() => new(useExportedRevisions: false);
    static StoryResourceCheckpointBindings Baked() => new(useExportedRevisions: true);

    internal static bool Run(string[] args, Action<bool, string> check)
    {
        if (args.Contains("--sdk-build-revision-fixtures"))
        {
            var large = StoryPerformance.Graph(1000);
            check(ResourceSaver.Save(large, LargePath) == Error.Ok, "Write large authored graph for export");
            var definition = new CutsceneDefinition { Graph = StoryPerformance.Graph(8), Id = "export-embedded" };
            check(ResourceSaver.Save(definition, EmbeddedPath) == Error.Ok, "Write embedded authored graph for export");

            return true;
        }

        int write = Array.IndexOf(args, "--sdk-write-revision-checkpoint");
        if (write >= 0)
        {
            var embedded = GD.Load<CutsceneDefinition>(EmbeddedPath).Graph!;
            var host = new StoryPerformance.Host();
            new StoryDurableRunner(embedded, Live(), host, host, "exported-revisions", "fixture").Start();
            File.WriteAllText(args[write + 1], JsonSerializer.Serialize(host.Saved));
            check(host.Saved != null, "Write a checkpoint using the live revision algorithm");
            return true;
        }

        int verify = Array.IndexOf(args, "--sdk-verify-exported-revisions");
        if (verify >= 0)
        {
            var large = GD.Load<StoryGraph>(LargePath);
            var embedded = GD.Load<CutsceneDefinition>(EmbeddedPath).Graph!;
            var campaign = GD.Load<StoryGraph>(CampaignPath);
            check(OS.HasFeature("template"), "Run the revision regression in an exported game");
            foreach (var graph in StoryGraphCalls.Graphs(campaign).Prepend(embedded).Prepend(large))
            {
                string computed = Live().Revision(graph);
                check(StoryExportedRevisions.Find(graph) == computed,
                    $"Export contains the legacy content revision for {graph.ResourcePath}");
                check(Baked().Revision(graph) == computed, "Baked bindings preserve the checkpoint revision");
            }
            var detached = ResourceLoader.Load<CutsceneDefinition>(EmbeddedPath,
                cacheMode: ResourceLoader.CacheMode.IgnoreDeep).Graph!;
            detached.Beats[1].Text += " changed";
            check(StoryExportedRevisions.Find(detached) == null && Baked().Revision(detached) != Live().Revision(embedded),
                "A detached, changed graph falls back even when an index exists for its original path");
            var dynamic = StoryPerformance.Graph(8);
            check(Baked().Revision(dynamic) == Live().Revision(dynamic), "An in-memory graph uses live revision calculation");

            var saved = JsonSerializer.Deserialize<StoryDurableCheckpoint>(File.ReadAllText(args[verify + 1]))!;
            var host = new StoryPerformance.Host { Saved = saved };
            var resumed = StoryDurableRunner.FromCheckpoint(embedded, new StoryResourceCheckpointBindings(), host, host, saved);
            resumed.Resume();
            check(resumed.Execution.Current.Id == "b1" && resumed.Execution.State == StoryExecution.ExecutionState.Dialogue,
                "An exported runner resumes an existing checkpoint written using live revisions");

            // An in-place edit preserves the cached instance and its baked index.
            string bakedRevision = Baked().Revision(embedded);
            embedded.Beats[1].Text += " changed in place";
            string liveRevision = Live().Revision(embedded);
            check(liveRevision != bakedRevision && new StoryResourceCheckpointBindings().Revision(embedded) == bakedRevision,
                "Exports use the baked revision by default");
            ProjectSettings.SetSetting("story_graph/durability/use_exported_revisions", false);
            check(new StoryResourceCheckpointBindings().Revision(embedded) == liveRevision,
                "The project setting opts out of baked lookup for modified packaged graphs");
            check(Baked().Revision(embedded) == bakedRevision,
                "An explicit binding override takes precedence over the project setting");
            return true;
        }

        int benchmark = Array.IndexOf(args, "--sdk-benchmark-exported-revisions");
        if (benchmark >= 0)
        {
            Benchmark(args[benchmark + 1], args[benchmark + 2] == "baked");
            return true;
        }
        return false;
    }

    internal static void VerifyLiveChanges(Action<bool, string> check)
    {
        const string path = "user://revision-reload.tres";
        var authored = StoryPerformance.Graph(8);
        check(ResourceSaver.Save(authored, path) == Error.Ok, "Write authored resource for revision reload");
        var cached = GD.Load<StoryGraph>(path);
        var bindings = Baked();
        string original = bindings.Revision(cached);
        authored.Beats[1].Text += " changed on disk";
        check(ResourceSaver.Save(authored, path) == Error.Ok, "Save a nested beat change");
        var reloaded = ResourceLoader.Load<StoryGraph>(path, cacheMode: ResourceLoader.CacheMode.ReplaceDeep);
        check(reloaded == cached && bindings.Revision(reloaded) != original &&
            bindings.Revision(reloaded) == Live().Revision(reloaded),
            "An in-place Godot reload updates the revision after a nested authored edit");
        DirAccess.RemoveAbsolute(path);

        var shared = GD.Load<StoryGraph>(CampaignPath);
        var isolated = ResourceLoader.Load<StoryGraph>(CampaignPath, cacheMode: ResourceLoader.CacheMode.IgnoreDeep);
        check(StoryResourceCheckpointBindings.BakeRevision(isolated) == Live().Revision(shared),
            "Export hashing preserves reference identity for shared dependencies loaded independently");
    }

    static void Benchmark(string path, bool baked)
    {
        var graph = GD.Load<StoryGraph>(LargePath);
        if (!OS.HasFeature("template") || StoryExportedRevisions.Find(graph) == null)
            throw new InvalidOperationException("Run against the exported fixture with baked revisions.");
        // Keep the authored subresource wrappers alive while runners are
        // collected, as in the main benchmark's shared-dependency fixture.
        var authored = new Resource[] { graph, graph.Catalog }.Concat(graph.Cast)
            .Concat(graph.Beats).Concat(graph.Links).ToArray();
        var bindings = baked ? new StoryResourceCheckpointBindings() : Live();
        var initialHost = new StoryPerformance.Host();
        new StoryDurableRunner(graph, bindings, initialHost, initialHost, "benchmark", "fixture").Start();
        var saved = initialHost.Saved!;
        object Measure(Action action)
        {
            action();
            StoryPerformance.Collect();
            var times = new double[12];
            var bytes = new long[times.Length];
            for (int i = 0; i < times.Length; i++)
            {
                long startBytes = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                action();
                times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                bytes[i] = GC.GetAllocatedBytesForCurrentThread() - startBytes;
                // Collect retired execution copies between samples, outside
                // the measurement, so one trial does not accumulate another's heap.
                StoryPerformance.Collect();
            }
            Array.Sort(times);
            Array.Sort(bytes);
            return new { median_ms = times[times.Length / 2], p95_ms = times[^1],
                median_allocated_bytes = bytes[bytes.Length / 2] };
        }
        var start = Measure(() => {
            var host = new StoryPerformance.Host();
            new StoryDurableRunner(graph, bindings, host, host, "benchmark", "fixture").Start();
        });
        StoryPerformance.Collect();
        var restore = Measure(() => {
            var host = new StoryPerformance.Host { Saved = saved };
            StoryDurableRunner.FromCheckpoint(graph, bindings, host, host, saved);
        });
        File.WriteAllText(path, JsonSerializer.Serialize(new { start, restore }, new JsonSerializerOptions { WriteIndented = true }));
        GC.KeepAlive(authored);
    }
}
