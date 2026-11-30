using Godot;
using System;
using System.Collections.Generic;

namespace StoryGraphKit;

/// <summary>Reusable authored setup for a single trigger. Host providers and state are resolved live.</summary>
internal sealed class StoryInteractionPreparation
{
    readonly StoryPreparationQueue _queue;
    readonly CutsceneDefinition _definition;
    readonly StorySession _session;
    readonly StoryGraph _graph;
    readonly object _token;
    readonly ulong _sceneVersion;
    readonly NodePath[] _paths;
    readonly Node[] _providers;
    readonly string[]? _finishOutcomes;

    StoryInteractionPreparation(StoryPreparationQueue queue, CutsceneDefinition definition, StorySession session,
        StoryGraph graph, object token, ulong sceneVersion, NodePath[] paths, Node[] providers, string[]? finishOutcomes)
    {
        _queue = queue;
        _definition = definition;
        _session = session;
        _graph = graph;
        _token = token;
        _sceneVersion = sceneVersion;
        _paths = paths;
        _providers = providers;
        _finishOutcomes = finishOutcomes;
    }

    internal static IEnumerable<int> Prepare(StoryPreparationQueue queue, CutsceneDefinition definition,
        StorySession session, StoryGraph graph, object token, Action<StoryInteractionPreparation> completed)
    {
        // Mount the view before capturing the tree version used by provider preparation.
        if (session.PrepareDialogueView()) yield return 0;
        ulong sceneVersion = queue.SceneVersion;
        var paths = new NodePath[session.CommandProviders.Count];
        var providers = new Node[paths.Length];
        for (int i = 0; i < paths.Length; i++)
        {
            if (queue.SceneVersion != sceneVersion || i >= session.CommandProviders.Count) yield break;
            paths[i] = session.CommandProviders[i];
            if (session.GetNodeOrNull(paths[i]) is not {} provider) yield break;
            providers[i] = provider;
            yield return 0;
        }

        // Exports can index finish beats ahead of time under the same immutability
        // contract as baked revisions. Live graphs keep their normal scan at activation.
        List<string>? outcomes = null;
        if (new StoryResourceCheckpointBindings().BakedRevision(graph) != null)
        {
            outcomes = new();
            foreach (var beat in graph.Beats)
            {
                if (beat?.Kind == StoryBeat.BeatKind.Finish) outcomes.Add(beat.Outcome);
                yield return 0;
            }
        }
        var result = new StoryInteractionPreparation(queue, definition, session, graph, token, sceneVersion,
            paths, providers, outcomes?.ToArray());
        if (result.Matches(queue, definition, session)) completed(result);
    }

    internal bool Matches(StoryPreparationQueue queue, CutsceneDefinition definition, StorySession session) =>
        _queue == queue && _definition == definition && _session == session && definition.Graph == _graph &&
        ReferenceEquals(queue.ReadyToken(_graph), _token) && SceneMatches(session);

    bool SceneMatches(StorySession session)
    {
        if (_session != session || !GodotObject.IsInstanceValid(session) || !session.IsInsideTree() ||
            _queue.SceneVersion != _sceneVersion || session.CommandProviders.Count != _paths.Length)
            return false;
        for (int i = 0; i < _paths.Length; i++)
            if (!Equals(_paths[i], session.CommandProviders[i]) || !GodotObject.IsInstanceValid(_providers[i]) ||
                !_providers[i].IsInsideTree() || _providers[i].IsQueuedForDeletion())
                return false;
        return true;
    }

    internal Node[]? TakeProviders(StorySession session)
    {
        if (!Matches(_queue, _definition, session)) return null;
        using var timing = Diagnostics.StoryProfiler.Measure("interaction preparation reuse", _graph);
        return _providers;
    }

    internal bool AddOutcomeErrors(CutsceneDefinition definition, List<string> errors)
    {
        if (_finishOutcomes == null || definition.Graph != _graph || !Matches(_queue, _definition, _session) ||
            new StoryResourceCheckpointBindings().BakedRevision(_graph) == null)
            return false;
        foreach (var outcome in _finishOutcomes)
            if (Array.IndexOf(definition.Outcomes, outcome) < 0) errors.Add("Undeclared graph outcome: " + outcome);
        return true;
    }
}
