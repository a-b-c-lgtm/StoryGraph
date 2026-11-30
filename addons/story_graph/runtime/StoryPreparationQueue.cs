using Godot;
using StoryGraphKit.Diagnostics;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace StoryGraphKit;

/// <summary>Opt-in preparation for registered interactions under a scene root. Run on the scene owner.</summary>
[GlobalClass]
public partial class StoryPreparationQueue : Node
{
    [Export] public Node? Scope { get; set; }
    /// <summary>Turn off to prepare only interactions requested by a hint or activation.</summary>
    [Export] public bool RegisterSceneGraphs { get; set; } = true;
    /// <summary>Spread live activation phases across frames after preparation.</summary>
    [Export] public bool StageActivation { get; set; } = true;
    [Export(PropertyHint.Range, "0,8,0.1,or_greater")] public double FrameBudgetMs { get; set; } = 1;
    [Export(PropertyHint.Range, "1,64,1,or_greater")] public int MaxReadyGraphs { get; set; } = 4;
    /// <summary>Optional host estimate of available time this frame, capped by FrameBudgetMs.</summary>
    public Func<double>? AvailableFrameBudget { get; set; }
    internal Action<ulong, StoryExecution.PreparationPhase, long>? MeasureStep { get; set; }
    internal Action<ulong, double>? MeasureFrame { get; set; }
    public int PendingCount { get; private set; }
    public int ReadyCount => _ready.Count;
    public int PreparedActivations { get; private set; }
    public int WaitingActivations { get; private set; }
    public int FailedPreparations { get; private set; }
    public int OverBudgetFrames { get; private set; }
    public double LastFrameMilliseconds { get; private set; }
    public double PeakFrameMilliseconds { get; private set; }
    public Exception? LastPreparationError { get; private set; }

    static readonly Dictionary<Node, StoryPreparationQueue> Scopes = new();
    Node? _root;
    readonly Dictionary<StoryGraph, Job> _jobs = new();
    readonly LinkedList<Job>[] _pending = { new(), new(), new() };
    readonly LinkedList<Job> _ready = new();
    readonly LinkedList<StoryTrigger> _interactions = new();
    readonly Dictionary<StoryTrigger, LinkedListNode<StoryTrigger>> _interactionJobs = new();
    internal ulong SceneVersion { get; private set; }

    sealed class Job
    {
        internal readonly object Token = new();
        internal readonly StoryGraph Graph;
        internal readonly LinkedListNode<Job> Link;
        internal readonly TaskCompletionSource<bool> Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Priority;
        internal IEnumerator<StoryExecution.PreparationPhase>? Steps;
        internal object? Snapshot;
        internal Job(StoryGraph graph) { Graph = graph; Link = new(this); }
    }

    public override void _EnterTree()
    {
        _root = Scope ?? GetParent() ?? this;
        if (!Scopes.TryAdd(_root, this))
        {
            GD.PushWarning("Assign one StoryPreparationQueue per scene scope.");
            _root = null;
        }
        if (_root != null) GetTree().TreeChanged += SceneChanged;
        SetProcess(false);
    }

    void SceneChanged() => SceneVersion++;

    internal static StoryPreparationQueue? For(Node interaction)
    {
        if (Scopes.Count == 0) return null;
        for (Node? node = interaction; node != null; node = node.GetParent())
            if (Scopes.TryGetValue(node, out var queue)) return queue;
        return null;
    }

    /// <summary>Register an already loaded graph. Preparation starts on a later process frame.</summary>
    public void Register(StoryGraph graph) => Enqueue(graph, 0);
    /// <summary>Raise a graph above automatic preparation without increasing the frame budget.</summary>
    public void Prioritize(StoryGraph graph) => Enqueue(graph, 1);

    internal void Prioritize(StoryTrigger trigger, StoryGraph graph)
    {
        if (Enqueue(graph, 1) == null || trigger.IsInteractionPrepared || _interactionJobs.ContainsKey(trigger))
            return;
        _interactionJobs.Add(trigger, _interactions.AddLast(trigger));
        SetProcess(true);
    }

    internal void Remove(StoryTrigger trigger)
    {
        if (_interactionJobs.Remove(trigger, out var node)) _interactions.Remove(node);
        trigger.StopInteractionPreparation();
    }

    bool ProcessInteraction()
    {
        if (_interactions.First?.Value is not {} trigger) return false;
        var graph = trigger.Definition?.Graph;
        if (graph != null && _jobs.TryGetValue(graph, out var job) && job.Link.List != null)
        {
            if (job.Snapshot == null) return false;
            try
            {
                if (trigger.StepInteractionPreparation(this, graph, job.Token)) return true;
            }
            catch (Exception error)
            {
                LastPreparationError = error;
                FailedPreparations++;
            }
        }
        Remove(trigger);
        return true;
    }

    internal object? ReadyToken(StoryGraph graph) =>
        _jobs.TryGetValue(graph, out var job) && job.Snapshot != null ? job.Token : null;

    Job? Enqueue(StoryGraph graph, int priority)
    {
        if (_root == null) return null;
        using var timing = StoryProfiler.Measure("preparation queue", graph);
        if (_jobs.TryGetValue(graph, out var job))
        {
            if (job.Link.List == _ready)
            {
                _ready.Remove(job.Link);
                _ready.AddLast(job.Link);
            }
            else if (job.Link.List != null && priority > job.Priority)
            {
                job.Link.List.Remove(job.Link);
                job.Priority = priority;
                _pending[priority].AddLast(job.Link);
            }
            return job;
        }

        job = new(graph) { Priority = priority };
        _jobs.Add(graph, job);
        _pending[priority].AddLast(job.Link);
        PendingCount++;
        SetProcess(true);
        return job;
    }

    /// <summary>Whether this scene currently retains a prepared snapshot for the graph.</summary>
    public bool IsPrepared(StoryGraph graph) => _jobs.TryGetValue(graph, out var job) && job.Snapshot != null;

    /// <summary>Prioritize a graph and wait for its snapshot without executing an interaction.
    /// Returns false when preparation is disabled, fails, or its scene exits.</summary>
    public async Task<bool> PrepareForActivation(StoryGraph graph, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!double.IsFinite(FrameBudgetMs) || FrameBudgetMs <= 0 || Enqueue(graph, 2) is not {} job) return false;
        if (job.Snapshot != null)
        {
            PreparedActivations++;
            return true;
        }
        if (job.Completion.Task.IsCompleted) return false;
        WaitingActivations++;
        while (!await job.Completion.Task.WaitAsync(cancellation))
        {
            if (_root == null || _jobs.TryGetValue(graph, out var current) && ReferenceEquals(current, job) ||
                Enqueue(graph, 2) is not {} replacement)
                return false;
            job = replacement;
        }
        return true;
    }

    /// <summary>Discard preparation for a root after replacing or editing its authored graph closure.</summary>
    public void Invalidate(StoryGraph graph)
    {
        if (!_jobs.Remove(graph, out var job)) return;
        if (job.Link.List == _ready)
            StoryExecution.ForgetPreparedSnapshot(graph, job.Snapshot!);
        else if (job.Link.List != null)
            PendingCount--;
        job.Link.List?.Remove(job.Link);
        job.Steps?.Dispose();
        job.Snapshot = null;
        job.Completion.TrySetResult(false);
    }

    public override void _Process(double delta)
    {
        LastFrameMilliseconds = 0;
        double budget = Math.Min(FrameBudgetMs, AvailableFrameBudget?.Invoke() ?? FrameBudgetMs);
        if (!double.IsFinite(budget) || budget <= 0) return;
        using var timing = StoryProfiler.Measure("preparation slice");
        long started = Stopwatch.GetTimestamp();
        var measure = MeasureStep;
        var measureFrame = MeasureFrame;
        ulong frame = measure != null || measureFrame != null ? Engine.GetProcessFrames() : 0;
        do
        {
            long stepStarted = measure != null ? Stopwatch.GetTimestamp() : 0;
            if (_pending[2].First == null && ProcessInteraction())
            {
                measure?.Invoke(frame, StoryExecution.PreparationPhase.Interaction, Stopwatch.GetTimestamp() - stepStarted);
                continue;
            }
            var job = _pending[2].First?.Value ?? _pending[1].First?.Value ?? _pending[0].First?.Value;
            if (job == null) break;
            try
            {
                job.Steps ??= StoryExecution.PrepareSnapshotSteps(job.Graph, snapshot => job.Snapshot = snapshot).GetEnumerator();
                if (job.Steps.MoveNext())
                {
                    measure?.Invoke(frame, job.Steps.Current, Stopwatch.GetTimestamp() - stepStarted);
                    continue;
                }
                Complete(job);
                measure?.Invoke(frame, StoryExecution.PreparationPhase.Publish, Stopwatch.GetTimestamp() - stepStarted);
                if (job.Priority == 2) break;
            }
            catch (Exception error)
            {
                LastPreparationError = error;
                FailedPreparations++;
                Complete(job);
            }
        } while (Stopwatch.GetElapsedTime(started).TotalMilliseconds < budget);

        LastFrameMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        measureFrame?.Invoke(frame, LastFrameMilliseconds);
        PeakFrameMilliseconds = Math.Max(PeakFrameMilliseconds, LastFrameMilliseconds);
        if (LastFrameMilliseconds > budget) OverBudgetFrames++;
        if (PendingCount == 0 && _interactions.Count == 0) SetProcess(false);
    }

    void Complete(Job job)
    {
        job.Link.List!.Remove(job.Link);
        PendingCount--;
        job.Steps?.Dispose();
        job.Steps = null;
        if (job.Snapshot != null)
        {
            _ready.AddLast(job.Link);
            while (_ready.Count > Math.Max(1, MaxReadyGraphs))
                Invalidate(_ready.First!.Value.Graph);
        }
        job.Completion.TrySetResult(job.Snapshot != null);
    }

    public override void _ExitTree()
    {
        if (_root != null)
        {
            GetTree().TreeChanged -= SceneChanged;
            Scopes.Remove(_root);
        }
        while (_interactions.First is {} pending) Remove(pending.Value);
        _root = null;
        foreach (var graph in new List<StoryGraph>(_jobs.Keys)) Invalidate(graph);
    }
}
