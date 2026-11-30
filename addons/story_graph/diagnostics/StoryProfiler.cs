using Godot;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace StoryGraphKit.Diagnostics;

public sealed record StoryProfileTiming(long Count, double TotalMs, double PeakMs, double LatestMs);
public sealed record StoryProfileSnapshot(int AuthoredGraphs, int ExecutionCopies, int Executing,
    int WaitingForPresentation, int WaitingForOperation, int TerminalRetained, int Ready,
    long DroppedRecords, string? LogError, IReadOnlyDictionary<string, StoryProfileTiming> Timings,
    double FrameMs, long EngineResources, long EngineMemoryBytes, long ManagedHeapBytes,
    long ManagedAllocatedBytes);

/// <summary>Opt-in process capture. Start, observe, sample and dispose on the Godot owner thread.
/// The writer receives plain data and never touches Godot objects.</summary>
public sealed class StoryProfiler : IDisposable
{
    internal static StoryProfiler? Current { get; private set; }
    readonly string _session = Guid.NewGuid().ToString("N");
    readonly string _role;
    public string? LogPath { get; }
    readonly Dictionary<ulong, WeakReference<StoryGraph>> _graphs = new();
    readonly List<WeakReference<StoryDurableRunner>> _runners = new();
    readonly Dictionary<string, StoryProfileTiming> _timings = new();
    readonly BlockingCollection<Record>? _records;
    readonly Task? _writer;
    long _dropped;
    string? _logError;
    bool _disposed;

    sealed record Record(int Version, string Session, string Role, DateTimeOffset Timestamp, string Kind,
        string? Graph, string? Execution, string? Phase, double? ElapsedMs, StoryProfileSnapshot? Snapshot, long? DroppedRecords = null);

    public static StoryProfiler Start(string role = "local", string? logPath = null, int bufferCapacity = 4096)
    {
        if (Current != null) throw new InvalidOperationException("A StoryGraph capture is already active.");
        if (bufferCapacity < 1) throw new ArgumentOutOfRangeException(nameof(bufferCapacity));
        return Current = new StoryProfiler(role, logPath, bufferCapacity);
    }

    StoryProfiler(string role, string? logPath, int bufferCapacity)
    {
        _role = role;
        LogPath = logPath;
        if (logPath == null) return;
        string path = ProjectSettings.GlobalizePath(logPath);
        _records = new(bufferCapacity);
        _writer = Task.Run(() => WriteLog(path));
        Enqueue("capture", null, null, null, null, null);
    }

    void WriteLog(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            using var stream = new StreamWriter(new FileStream(path, FileMode.CreateNew, System.IO.FileAccess.Write, FileShare.Read));
            while (!_records!.IsCompleted)
            {
                if (_records.TryTake(out var record, 250))
                {
                    stream.WriteLine(JsonSerializer.Serialize(record));
                    for (int i = 1; i < 64 && _records.TryTake(out record); i++)
                        stream.WriteLine(JsonSerializer.Serialize(record));
                }
                stream.Flush();
            }
            stream.WriteLine(JsonSerializer.Serialize(new Record(1, _session, _role, DateTimeOffset.UtcNow,
                "end", null, null, null, null, null, _dropped)));
        }
        catch (Exception error) { Volatile.Write(ref _logError, error.Message); }
    }

    void Enqueue(string kind, string? graph, string? execution, string? phase, double? ms, StoryProfileSnapshot? snapshot)
    {
        if (_records == null || _disposed || Volatile.Read(ref _logError) != null) return;
        if (!_records.TryAdd(new(1, _session, _role, DateTimeOffset.UtcNow, kind, graph, execution, phase, ms, snapshot)))
            _dropped++;
    }

    /// <summary>Register a loaded host resource without retaining it. Call on the scene or execution owner.</summary>
    public void ObserveGraph(StoryGraph graph)
    {
        var id = graph.GetInstanceId();
        if (!_graphs.TryGetValue(id, out var known) || !known.TryGetTarget(out _))
            _graphs[id] = new(graph);
    }

    public void Track(StoryDurableRunner runner)
    {
        if (Current != this) throw new ObjectDisposedException(nameof(StoryProfiler));
        runner.ObserveProfile();
    }

    internal void ObserveRunner(StoryDurableRunner runner, IEnumerable<StoryGraph> sources)
    {
        foreach (var source in sources) ObserveGraph(source);
        _runners.Add(new(runner));
    }

    internal static Timing Measure(string phase, StoryGraph? graph = null, string? execution = null) =>
        Current is {} profiler ? new(profiler, phase, graph, execution) : default;

    internal readonly struct Timing : IDisposable
    {
        readonly StoryProfiler? _profiler;
        readonly string? _phase, _graph, _execution;
        readonly long _start;
        readonly StoryActivationTrace.Scope _activation;

        internal Timing(StoryProfiler profiler, string phase, StoryGraph? graph, string? execution)
        {
            _activation = StoryActivationTrace.Enter(phase);
            _profiler = profiler;
            _phase = phase;
            _graph = graph == null ? null : GraphId(graph);
            _execution = execution;
            _start = Stopwatch.GetTimestamp();
        }

        public void Dispose()
        {
            if (_profiler is {} profiler && !profiler._disposed)
                profiler.RecordTiming(_phase!, _graph, _execution, Stopwatch.GetElapsedTime(_start).TotalMilliseconds);
            _activation.Dispose();
        }
    }

    internal void RecordWait(StoryGraph graph, string execution, long timestamp) =>
        RecordTiming("operation wait (elapsed)", GraphId(graph), execution, Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds);

    static string GraphId(StoryGraph graph)
    {
        string path = graph.ResourcePath;
        return path.Length == 0 ? graph.Title : path;
    }

    void RecordTiming(string phase, string? graph, string? execution, double ms)
    {
        _timings.TryGetValue(phase, out var previous);
        _timings[phase] = new((previous?.Count ?? 0) + 1, (previous?.TotalMs ?? 0) + ms,
            Math.Max(previous?.PeakMs ?? 0, ms), ms);
        Enqueue("timing", graph, execution, phase, ms, null);
    }

    /// <summary>Return counters and enqueue the same summary for the file sink. Sample at a low rate.</summary>
    public StoryProfileSnapshot Sample()
    {
        foreach (var entry in _graphs.ToArray())
            if (!entry.Value.TryGetTarget(out var graph) || !GodotObject.IsInstanceValid(graph))
                _graphs.Remove(entry.Key);
        var snapshots = new HashSet<object>();
        int copies = 0, executing = 0, presentation = 0, operation = 0, terminal = 0, ready = 0;
        for (int index = _runners.Count - 1; index >= 0; index--)
        {
            if (!_runners[index].TryGetTarget(out var runner)) { _runners.RemoveAt(index); continue; }
            if (snapshots.Add(runner.Execution.ProfileSnapshot)) copies += runner.Execution.ProfileGraphCount;
            if (runner.ProfileExecuting) executing++;
            else if (!runner.Active) terminal++;
            else switch (runner.Execution.State)
            {
                case StoryExecution.ExecutionState.Dialogue:
                case StoryExecution.ExecutionState.Choice: presentation++; break;
                case StoryExecution.ExecutionState.ExternalWait: operation++; break;
                default: ready++; break;
            }
        }
        var snapshot = new StoryProfileSnapshot(_graphs.Count, copies, executing, presentation, operation,
            terminal, ready, _dropped, Volatile.Read(ref _logError), new Dictionary<string, StoryProfileTiming>(_timings),
            Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000,
            (long)Performance.GetMonitor(Performance.Monitor.ObjectResourceCount),
            (long)Performance.GetMonitor(Performance.Monitor.MemoryStatic),
            GC.GetTotalMemory(false), GC.GetTotalAllocatedBytes());
        Enqueue("sample", null, null, null, null, snapshot);
        return snapshot;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (Current == this) Current = null;
        _records?.CompleteAdding();
        _writer?.GetAwaiter().GetResult();
        _records?.Dispose();
        _graphs.Clear();
        _runners.Clear();
    }
}

/// <summary>Exclusive owner-thread wall time for a single synchronous activation call.
/// Nested scopes charge only their own time. Stop before waiting for a frame or a task.</summary>
internal sealed class StoryActivationTrace
{
    [ThreadStatic] static StoryActivationTrace? _current;
    const string Boundary = "benchmark boundary";
    readonly Dictionary<string, long> _ticks = new(StringComparer.Ordinal);
    string _phase = Boundary;
    long _since;

    internal void Start(long now)
    {
        if (_current != null || _ticks.Count != 0)
            throw new InvalidOperationException("An activation trace can run only once on its owner thread.");
        _since = now;
        _current = this;
    }

    internal Dictionary<string, double> Stop(long now)
    {
        if (_current != this || _phase != Boundary)
            throw new InvalidOperationException("Finish the synchronous activation before reading its trace.");
        _current = null;
        ChangePhase(Boundary, now);
        return _ticks.ToDictionary(pair => pair.Key, pair => pair.Value * (1000.0 / Stopwatch.Frequency));
    }

    void ChangePhase(string phase, long now)
    {
        _ticks[_phase] = _ticks.GetValueOrDefault(_phase) + now - _since;
        _phase = phase;
        _since = now;
    }

    internal static Scope Enter(string phase) => _current is {} trace ? new(trace, phase) : default;

    internal readonly struct Scope : IDisposable
    {
        readonly StoryActivationTrace? _trace;
        readonly string? _previous;

        internal Scope(StoryActivationTrace trace, string phase)
        {
            _trace = trace;
            _previous = trace._phase;
            trace.ChangePhase(phase, Stopwatch.GetTimestamp());
        }

        public void Dispose()
        {
            if (_trace != null) _trace.ChangePhase(_previous!, Stopwatch.GetTimestamp());
        }
    }
}
