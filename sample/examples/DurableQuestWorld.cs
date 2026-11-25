using System;
using System.Collections.Generic;
namespace SignalHouseSample.Examples;

// Retained world state and temporary subscriptions are separate. Restore recreates subscriptions.
public sealed class DurableQuestWorld : IReferenceQuestWorld
{
    sealed class Lease : IDisposable
    {
        Action? _release;public Lease(Action release)=>_release=release;
        public void Dispose(){var release=_release;_release=null;release?.Invoke();}
    }
    readonly DurableQuestStore _store;readonly Dictionary<string,Action> _listeners=new();
    public DurableQuestWorld(DurableQuestStore store)=>_store=store;
    public double CampaignTime=>0; // This graph uses a retained signal, not a timer.
    public int Subscriptions=>_listeners.Count;
    public bool CheckAndSubscribe(string signal,string operationId,Action completed,out IDisposable? subscription){
        if(signal!="offering")throw new InvalidOperationException("Unknown retained signal.");
        if(_store.Offering){subscription=null;return true;}
        _listeners.Add(operationId,completed);subscription=new Lease(()=>_listeners.Remove(operationId));return false;
    }
    public void PlaceOffering(){
        _store.PlaceOffering(); // Persist world state before notifying the quest.
        foreach(var listener in new List<Action>(_listeners.Values))listener();
    }
    public void GrantReward(string operationId)=>_store.GrantReward(operationId);
    public void ReleasePresentation(string requestId){} // This example has no character control capture.
}
