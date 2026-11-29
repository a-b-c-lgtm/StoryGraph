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
        internal readonly Dictionary<string, FactDefinition> Catalog;
        internal readonly Dictionary<string, bool> Defaults;
        readonly Dictionary<StoryGraph, string> _revisions;
        readonly Resource[] _assets;

        internal Snapshot(StoryGraph graph, IReadOnlyDictionary<StoryGraph, (string Id, string Revision)>? content, Resource[] assets)
        {
            Root = GraphCopy.ForExecution(graph, isolateInputs: true);
            using var originals = StoryGraphCalls.Graphs(graph).GetEnumerator();
            foreach (var copy in StoryGraphCalls.Graphs(Root))
            {
                originals.MoveNext();
                Frames.Add(copy, new Frame(copy));
                Sources.Add(copy, originals.Current);
            }
            Catalog = Root.Catalog.Facts.ToDictionary(fact => fact.Id);
            Defaults = Catalog.ToDictionary(pair => pair.Key, pair => pair.Value.DefaultValue);
            _revisions = content?.ToDictionary(pair => pair.Key, pair => pair.Value.Revision) ?? new();
            _assets = assets;
        }

        internal bool Matches(IReadOnlyDictionary<StoryGraph, (string Id, string Revision)> content, Resource[] assets) =>
            _revisions.Count == content.Count &&
            content.All(pair => _revisions.TryGetValue(pair.Key, out var revision) && revision == pair.Value.Revision) &&
            _assets.AsSpan().SequenceEqual(assets);
    }

    static readonly ConditionalWeakTable<StoryGraph, List<WeakReference<Snapshot>>> Snapshots = new();

    static Snapshot Prepare(StoryGraph graph, IReadOnlyDictionary<StoryGraph, (string Id, string Revision)>? content)
    {
        if (content == null) return new Snapshot(graph, null, Array.Empty<Resource>());

        var assets = AssetBindings(content.Keys);
        var versions = Snapshots.GetValue(graph, _ => new());
        lock (versions)
        {
            for (int i = versions.Count - 1; i >= 0; i--)
            {
                if (!versions[i].TryGetTarget(out var snapshot)) versions.RemoveAt(i);
                else if (snapshot.Matches(content, assets)) return snapshot;
            }
            var prepared = new Snapshot(graph, content, assets);
            versions.Add(new(prepared));
            return prepared;
        }
    }

    // Content hashes can match when an author replaces a canonical resource
    // with equal content. A snapshot must bind the new resource in that case.
    static Resource[] AssetBindings(IEnumerable<StoryGraph> graphs)
    {
        var assets = new List<Resource>();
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
            foreach (var fact in graph.Catalog.Facts) Add(fact);
            foreach (var character in graph.Cast) Add(character);
            foreach (var input in graph.Inputs) Argument(input.DefaultValue);
            foreach (var binding in graph.FactAccess) Add(binding.Fact);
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
            }
        }
        return assets.ToArray();
    }
}
