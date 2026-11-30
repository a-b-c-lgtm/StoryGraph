using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace StoryGraphKit;

public sealed partial class StoryExecution
{
    // These resources and indexes are private to the interpreter. Runners only
    // read them, and public resource access materializes an independent view.
    sealed class Snapshot
    {
        internal readonly StoryGraph Root;
        internal readonly Dictionary<StoryGraph, Frame> Frames = new();
        internal readonly Dictionary<StoryGraph, StoryGraph> Sources = new();
        internal readonly Dictionary<string, FactDefinition> Catalog = new();
        internal readonly Dictionary<string, bool> Defaults = new();
        readonly Dictionary<StoryGraph, string> _revisions;
        readonly Resource[] _assets;

        internal Snapshot(StoryGraph root, Dictionary<StoryGraph, string> revisions, Resource[] assets)
        {
            Root = root;
            _revisions = revisions;
            _assets = assets;
        }

        internal IEnumerable<int> Index(StoryGraph copy, StoryGraph source)
        {
            var frame = new Frame(copy);
            foreach (var step in frame.Index()) yield return step;
            Frames.Add(copy, frame);
            Sources.Add(copy, source);
        }

        internal IEnumerable<int> IndexCatalog()
        {
            foreach (var fact in Root.Catalog.Facts)
            {
                Catalog.Add(fact.Id, fact);
                Defaults.Add(fact.Id, fact.DefaultValue);
                yield return 0;
            }
        }

        internal bool Matches(IReadOnlyDictionary<StoryGraph, (string Id, string Revision)> content, Resource[] assets) =>
            _revisions.Count == content.Count &&
            content.All(pair => _revisions.TryGetValue(pair.Key, out var revision) && revision == pair.Value.Revision) &&
            _assets.AsSpan().SequenceEqual(assets);
    }

    static readonly ConditionalWeakTable<StoryGraph, List<WeakReference<Snapshot>>> Snapshots = new();

    static Snapshot Prepare(StoryGraph graph, IReadOnlyDictionary<StoryGraph, (string Id, string Revision)>? content)
    {
        if (content == null) return BuildSnapshot(graph, null, Array.Empty<Resource>());

        Resource[] assets;
        using (Diagnostics.StoryActivationTrace.Enter("collect snapshot resource identities"))
            assets = AssetBindings(content.Keys);
        var versions = Snapshots.GetValue(graph, _ => new());
        lock (versions)
        {
            for (int i = versions.Count - 1; i >= 0; i--)
            {
                if (!versions[i].TryGetTarget(out var snapshot)) versions.RemoveAt(i);
                else if (snapshot.Matches(content, assets))
                {
                    using var timing = Diagnostics.StoryProfiler.Measure("snapshot reuse", graph);
                    return snapshot;
                }
            }
            var prepared = BuildSnapshot(graph, content, assets);
            versions.Add(new(prepared));
            return prepared;
        }
    }

    static Snapshot BuildSnapshot(StoryGraph graph,
        IReadOnlyDictionary<StoryGraph, (string Id, string Revision)>? content, Resource[] assets)
    {
        var copy = GraphCopy.ForExecution(graph, isolateInputs: true);
        var snapshot = new Snapshot(copy, content?.ToDictionary(pair => pair.Key, pair => pair.Value.Revision) ?? new(), assets);
        using var sources = StoryGraphCalls.Graphs(graph).GetEnumerator();
        foreach (var member in StoryGraphCalls.Graphs(copy))
        {
            sources.MoveNext();
            foreach (var _ in snapshot.Index(member, sources.Current)) { }
        }
        foreach (var _ in snapshot.IndexCatalog()) { }
        return snapshot;
    }

    internal enum PreparationPhase
    {
        DiscoverGraphs,
        ReadRevision,
        CollectResources,
        CopyGraphs,
        IndexGraphs,
        IndexFacts,
        CheckRevision,
        Publish,
        Interaction,
    }

    // A scene retains the returned snapshot. The cache itself holds only weak references.
    internal static IEnumerable<PreparationPhase> PrepareSnapshotSteps(StoryGraph root, Action<object> completed)
    {
        var graphs = new List<StoryGraph>();
        var copies = new Dictionary<StoryGraph, StoryGraph>();
        var seen = new HashSet<StoryGraph>();
        var pending = new Stack<StoryGraph>();
        pending.Push(root);
        while (pending.TryPop(out var graph))
        {
            if (!seen.Add(graph)) continue;
            graphs.Add(graph);
            foreach (var beat in graph.Beats)
            {
                if (beat?.Kind == StoryBeat.BeatKind.CallGraph && beat.CalledGraph is {} child) pending.Push(child);
                yield return PreparationPhase.DiscoverGraphs;
            }
        }

        var bindings = new StoryResourceCheckpointBindings();
        var revisions = new Dictionary<StoryGraph, string>();
        foreach (var graph in graphs)
        {
            foreach (var _ in bindings.PrepareRevision(graph, revision => revisions.Add(graph, revision))) yield return PreparationPhase.ReadRevision;
        }

        var assets = new List<Resource>();
        foreach (var _ in CollectAssets(graphs, assets)) yield return PreparationPhase.CollectResources;
        foreach (var _ in GraphCopy.PrepareClosure(graphs, copies)) yield return PreparationPhase.CopyGraphs;
        var snapshot = new Snapshot(copies[root], revisions, assets.ToArray());
        foreach (var graph in graphs)
            foreach (var _ in snapshot.Index(copies[graph], graph)) yield return PreparationPhase.IndexGraphs;
        foreach (var _ in snapshot.IndexCatalog()) yield return PreparationPhase.IndexFacts;

        // Live resources can change between steps. Check again before publishing.
        // Activation also independently checks the complete closure and resource identities.
        foreach (var graph in graphs)
        {
            string? revision = null;
            foreach (var _ in bindings.PrepareRevision(graph, value => revision = value)) yield return PreparationPhase.CheckRevision;
            if (revisions[graph] != revision)
                throw new InvalidOperationException("Story graph changed during preparation.");
        }

        var versions = Snapshots.GetValue(root, _ => new());
        lock (versions)
        {
            versions.RemoveAll(reference => !reference.TryGetTarget(out _));
            versions.Add(new(snapshot));
        }
        completed(snapshot);
    }

    internal static void ForgetPreparedSnapshot(StoryGraph graph, object snapshot)
    {
        if (!Snapshots.TryGetValue(graph, out var versions)) return;
        lock (versions)
            versions.RemoveAll(reference => !reference.TryGetTarget(out var candidate) || ReferenceEquals(candidate, snapshot));
    }

    // Content hashes can match when an author replaces a canonical resource
    // with equal content. A snapshot must bind the new resource in that case.
    static Resource[] AssetBindings(IEnumerable<StoryGraph> graphs)
    {
        var assets = new List<Resource>();
        foreach (var _ in CollectAssets(graphs, assets)) { }
        return assets.ToArray();
    }

    static IEnumerable<int> CollectAssets(IEnumerable<StoryGraph> graphs, List<Resource> assets)
    {
        void Add(Resource? resource) { if (resource != null) assets.Add(resource); }
        void Argument(StoryArgument? argument) => Add(argument?.Reference);
        void Call(StoryCall? call)
        {
            if (call != null) foreach (var argument in call.Arguments) Argument(argument);
        }
        var predicates = new HashSet<StoryPredicate>();
        void Predicate(StoryPredicate? predicate)
        {
            if (predicate == null || !predicates.Add(predicate)) return;
            Add(predicate.Fact);
            Call(predicate.Call);
            foreach (var child in predicate.Children) Predicate(child);
        }

        foreach (var graph in graphs)
        {
            foreach (var fact in graph.Catalog.Facts) { Add(fact); yield return 0; }
            foreach (var character in graph.Cast) { Add(character); yield return 0; }
            foreach (var input in graph.Inputs) { Argument(input.DefaultValue); yield return 0; }
            foreach (var binding in graph.FactAccess) { Add(binding.Fact); yield return 0; }
            foreach (var beat in graph.Beats)
            {
                Add(beat.Character);
                Add(beat.Condition);
                Predicate(beat.Predicate);
                foreach (var pair in beat.InputValues) Argument(pair.Value);
                foreach (var token in beat.TextTokens) Call(token.Call);
                foreach (var choice in beat.Choices) Add(choice?.Condition);
                foreach (var action in beat.Actions)
                {
                    Add(action?.Fact);
                    Call(action?.Call);
                }
                yield return 0;
            }
        }
    }
}
