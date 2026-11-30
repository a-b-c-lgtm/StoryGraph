using Godot;
using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Text;
using System.IO;
using System.Globalization;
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
    const string InvalidPath = FixtureDirectory + "ExportRevisionInvalid.tres";
    const string CommandPath = "res://content/SignalHouse/LightBeacon.tres";
    const string CampaignPath = "res://content/Harbor/CampaignDirect.tres";

    static StoryResourceCheckpointBindings Live() => new(useExportedRevisions: false);
    static StoryResourceCheckpointBindings Baked() => new(useExportedRevisions: true);

    internal static bool Run(string[] args, Action<bool, string> check)
    {
        if (args.Contains("--sdk-build-revision-fixtures"))
        {
            var large = StoryPerformance.Graph(1000);
            check(ResourceSaver.Save(large, LargePath) == Error.Ok, "Write large authored graph for export");
            var invalid = StoryPerformance.Graph(8);
            invalid.Beats[1].Text = "";
            check(ResourceSaver.Save(invalid, InvalidPath) == Error.Ok, "Write an invalid authored graph for export fallback");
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
                    $"Export contains the current live content revision for {graph.ResourcePath}");
                check(Baked().Revision(graph) == computed, "Baked bindings preserve the checkpoint revision");
                var inspection = Baked().InspectRevision(graph);
                string? index = StoryResourceCheckpointBindings.ReadExportedRevisionIndex(graph.ResourcePath);
                check(inspection.Status == StoryRevisionLookupStatus.Baked && inspection.Revision == computed &&
                    inspection.IndexPath?.EndsWith(".idx", StringComparison.Ordinal) == true &&
                    index?.StartsWith("STORYGRAPH-REVISIONS\t2\n", StringComparison.Ordinal) == true,
                    "Debug lookup reports the effective baked revision and can read the mounted index");
            }
            check(StoryRuntimeValidation.IsCertified(large) && StoryRuntimeValidation.IsCertified(embedded) &&
                StoryRuntimeValidation.IsCertified(campaign),
                "Valid packaged graphs and their called graphs have usable structural certificates");
            var withCommand = GD.Load<StoryGraph>(CommandPath);
            check(StoryExportedRevisions.FindEntry(withCommand, out _, out _)?.Validation is { Length: 64 } &&
                StoryRuntimeValidation.IsCertified(withCommand),
                "Export validation binds command graphs to the shipped command contract");
            var invalid = GD.Load<StoryGraph>(InvalidPath);
            check(StoryExportedRevisions.FindEntry(invalid, out _, out _) is { Validation: null } &&
                StoryRuntimeValidation.Errors(invalid).Count > 0,
                "Invalid packaged graphs retain their revision and are rejected by live validation");
            using (var profile = StoryGraphKit.Diagnostics.StoryProfiler.Start("exported-structure"))
            {
                check(StoryRuntimeValidation.Errors(large).Count == 0 &&
                    profile.Sample().Timings.ContainsKey("exported structural validation reuse") &&
                    !profile.Sample().Timings.ContainsKey("structural validation"),
                    "A structural certificate bypasses a live graph scan");
            }
            File.WriteAllText(args[verify + 2], StoryResourceCheckpointBindings.ReadExportedRevisionIndex(embedded.ResourcePath)!);
            var detached = ResourceLoader.Load<CutsceneDefinition>(EmbeddedPath,
                cacheMode: ResourceLoader.CacheMode.IgnoreDeep).Graph!;
            detached.Beats[1].Text += " changed";
            check(StoryExportedRevisions.Find(detached) == null && Baked().Revision(detached) != Live().Revision(embedded),
                "A detached, changed graph falls back even when an index exists for its original path");
            check(!StoryRuntimeValidation.IsCertified(detached),
                "A detached resource cannot use a packaged structural certificate");
            var detachedInspection = Baked().InspectRevision(detached);
            check(detachedInspection.Status == StoryRevisionLookupStatus.DetachedResource &&
                detachedInspection.Revision == Live().Revision(detached),
                "Debug lookup explains the detached resource fallback and returns the live revision");
            var dynamic = StoryPerformance.Graph(8);
            check(Baked().Revision(dynamic) == Live().Revision(dynamic), "An in-memory graph uses live revision calculation");

            var saved = JsonSerializer.Deserialize<StoryDurableCheckpoint>(File.ReadAllText(args[verify + 1]))!;
            var host = new StoryPerformance.Host { Saved = saved };
            var resumed = StoryDurableRunner.FromCheckpoint(embedded, new StoryResourceCheckpointBindings(), host, host, saved);
            resumed.Resume();
            check(resumed.Execution.Current.Id == "b1" && resumed.Execution.State == StoryExecution.ExecutionState.Dialogue,
                "An exported runner resumes an existing checkpoint written using live revisions");

            ProjectSettings.SetSetting("story_graph/validation/use_exported_structure", false);
            check(!StoryRuntimeValidation.IsCertified(embedded) &&
                new StoryResourceCheckpointBindings().Revision(embedded) == Live().Revision(embedded),
                "Structural validation can be disabled independently of revision lookup");
            ProjectSettings.SetSetting("story_graph/validation/use_exported_structure", true);

            // An in-place edit preserves the cached instance and its baked index.
            string bakedRevision = Baked().Revision(embedded);
            embedded.Beats[1].Text += " changed in place";
            string liveRevision = Live().Revision(embedded);
            check(liveRevision != bakedRevision && new StoryResourceCheckpointBindings().Revision(embedded) == bakedRevision,
                "Exports use the baked revision by default");
            ProjectSettings.SetSetting("story_graph/durability/use_exported_revisions", false);
            embedded.Beats[1].Text = "";
            check(!StoryRuntimeValidation.IsCertified(embedded) && StoryRuntimeValidation.Errors(embedded).Count > 0,
                "Mutable packaged graphs retain live structural validation");
            check(new StoryResourceCheckpointBindings().Revision(embedded) == Live().Revision(embedded),
                "The project setting opts out of baked lookup for modified packaged graphs");
            check(new StoryResourceCheckpointBindings().InspectRevision(embedded).Status ==
                StoryRevisionLookupStatus.LiveByConfiguration, "Debug lookup explains the project opt-out");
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
        VerifyIndexCodec(check);
        VerifyArgumentCodec(check);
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

    static void VerifyArgumentCodec(Action<bool, string> check)
    {
        const string identity = "quest:reward,猫\t\n";
        var reward = new TestItem();
        var codec = new StoryResourceCheckpointBindings(
            resource => resource == reward ? identity : throw new InvalidOperationException("Unexpected reference."),
            key => key == identity ? reward : throw new InvalidOperationException("Unexpected identity."));
        var arguments = new StoryArgument[]
        {
            new() { Kind = StoryArgument.ValueKind.Text, Text = "" },
            new() { Kind = StoryArgument.ValueKind.Text, Text = "a1:t: \"line\"\n猫\t,:" },
            new() { Kind = StoryArgument.ValueKind.Number, Number = Math.BitIncrement(1.0) },
            new() { Kind = StoryArgument.ValueKind.Number, Number = -0.0 },
            new() { Kind = StoryArgument.ValueKind.Integer, Integer = int.MinValue },
            new() { Kind = StoryArgument.ValueKind.Boolean, Boolean = false },
            new() { Kind = StoryArgument.ValueKind.Boolean, Boolean = true },
            new() { Kind = StoryArgument.ValueKind.Reference, Reference = reward },
            new() { Kind = StoryArgument.ValueKind.Vector, Vector = new(float.Epsilon, -1.25f) },
            new() { Kind = StoryArgument.ValueKind.Colour, Colour = new(0.25f, -0.5f, 1.25f, 0.75f) },
        };

        CultureInfo culture = CultureInfo.CurrentCulture;
        string[] encoded = arguments.Select(codec.Encode).ToArray();
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            check(arguments.Select(codec.Encode).SequenceEqual(encoded) &&
                encoded.Zip(arguments).All(pair =>
                {
                    var decoded = codec.Decode(pair.First);
                    return decoded.Kind == pair.Second.Kind && codec.Encode(decoded) == pair.First &&
                        Equals(decoded.Value(), pair.Second.Value());
                }), "Durable arguments round-trip every type across cultures with Unicode, delimiters and precise values");
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }

        bool Rejected(Action action)
        {
            try { action(); return false; }
            catch (InvalidOperationException) { return true; }
        }

        string[] invalid =
        {
            "{\"Kind\":0}", "a2:t:old", "a1:", "a1:x:unknown", "a1:b: true", "a1:r: ",
            "a1:n:NaN", "a1:n:1e999", "a1:i:2147483648", "a1:v:1,2,3", "a1:v:1,",
            "a1:c:1,2,3", "a1:c:1,2,3,Infinity",
        };
        check(invalid.All(value => Rejected(() => codec.Decode(value))) &&
            Rejected(() => codec.Encode(new() { Kind = StoryArgument.ValueKind.Number, Number = double.NaN })) &&
            Rejected(() => codec.Encode(new() { Kind = StoryArgument.ValueKind.Vector, Vector = new(float.PositiveInfinity, 0) })) &&
            Rejected(() => codec.Encode(new() { Kind = StoryArgument.ValueKind.Reference })),
            "Durable arguments reject old encodings, invalid values, missing references and nonfinite components");
    }

    static void VerifyIndexCodec(Action<bool, string> check)
    {
        const string header = "STORYGRAPH-REVISIONS\t1\n";
        const string first = "res://" + "Graph.tscn::first";
        const string second = "res://" + "Graph.tscn::localized-猫\\tab\tline\nend\r";
        string revision = new('a', 64);
        string secondRevision = new('b', 64);
        var entries = new Dictionary<string, string> { [second] = secondRevision, [first] = revision };
        string encoded = Encoding.UTF8.GetString(StoryExportedRevisions.Encode(entries));
        check(encoded.StartsWith(header + revision + "\t" + first + "\n", StringComparison.Ordinal) &&
            StoryExportedRevisions.Decode(encoded, first, out var baked) == revision &&
            baked == StoryRevisionLookupStatus.Baked &&
            StoryExportedRevisions.Decode(encoded, second, out _) == secondRevision,
            "Revision index is deterministic and round-trips embedded and escaped resource paths");
        string certified = Encoding.UTF8.GetString(StoryExportedRevisions.EncodeCertified(
            new Dictionary<string, StoryExportedRevisions.Entry> { [second] = new(secondRevision, null), [first] = new(revision, "0") }));
        check(StoryExportedRevisions.DecodeEntry(certified, first, out _) is { Validation: "0" } entry &&
            entry.Revision == revision && StoryExportedRevisions.DecodeEntry(certified, second, out _) is { Validation: null } &&
            StoryExportedRevisions.DecodeEntry(encoded, first, out _) is { Validation: null },
            "The new index retains revision-only entries and round-trips validation certificates");
        check(StoryExportedRevisions.DecodeEntry(certified.Replace("\t0\t", "\tz\t"), first, out var invalidCertificate) == null &&
            invalidCertificate == StoryRevisionLookupStatus.MalformedIndex, "Malformed structural metadata falls back");
        check(StoryExportedRevisions.Decode(encoded, "res://" + "missing.tres", out var missing) == null &&
            missing == StoryRevisionLookupStatus.EntryMissing, "An absent index entry falls back");
        check(StoryExportedRevisions.Decode("STORYGRAPH-REVISIONS\t99\n", first, out var version) == null &&
            version == StoryRevisionLookupStatus.UnsupportedFormat, "An unknown index format falls back");
        foreach (string malformed in new[] { "", header + "short\t" + first, encoded + revision + "\t" + first,
                     encoded + revision + "\tres://bad\\q" })
        {
            check(StoryExportedRevisions.Decode(malformed, first, out var status) == null &&
                status == StoryRevisionLookupStatus.MalformedIndex, "An invalid revision index falls back");
        }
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
