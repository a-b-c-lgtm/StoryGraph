using System;
using System.Collections.Generic;
using System.Linq;

namespace SignalHouseSample.Examples;

// Game-specific rules and retained events. The graph decides what follows an event.
public sealed class HarborWorld : IReferenceQuestWorld
{
    readonly DurableQuestStore _store;
    readonly Dictionary<string, (string Signal, Action Complete)> _waiting = new();

    public HarborWorld(DurableQuestStore store) => _store = store;
    public double CampaignTime => 0;
    public string Location => _store.Location;
    public bool Ready(string signal) => _store.HasSignal(signal);
    public bool Awaiting(string signal) => _waiting.Values.Any(wait => wait.Signal == signal);
    public string? PendingSignal => _waiting.Count == 0 ? null : _waiting.Values.First().Signal;

    public void Record(string signal, string? destination = null)
    {
        _store.RecordSignal(signal, destination);
        foreach (var wait in new List<(string Signal, Action Complete)>(_waiting.Values))
            if (wait.Signal == signal) wait.Complete();
    }

    public bool CheckAndSubscribe(string signal, string operation, Action complete, out IDisposable? subscription)
    {
        if (Ready(signal)) { subscription = null; return true; }
        _waiting.Add(operation, (signal, complete));
        subscription = new Subscription(() => _waiting.Remove(operation));
        return false;
    }

    public void GrantReward(string operation) => _store.GrantReward(operation);
    public void ReleasePresentation(string request) { }

    sealed class Subscription(Action release) : IDisposable
    {
        public void Dispose() => release();
    }
}
