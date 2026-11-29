using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using StoryGraphKit;
namespace SignalHouseSample.Examples;

// A single-owner, local-file example. A production server supplies its own database,
// ownership/fencing, migrations and backup policy. No SDK save backend is implied.
public sealed class DurableQuestStore : IStoryDurableStore
{
    public sealed class Document
    {
        public int Version {get;set;}=1;
        public StoryDurableCheckpoint? Checkpoint {get;set;}
        public Dictionary<string,bool> Facts {get;set;}=new();
        public long FactVersion {get;set;}
        public bool Offering {get;set;}
        public string Location {get;set;}="Harbor";
        public HashSet<string> Signals {get;set;}=new();
        public int Rewards {get;set;}
        public HashSet<string> RewardOperations {get;set;}=new();
    }
    readonly string _path;Document _data;
    public DurableQuestStore(string path){
        _path=path;
        _data=File.Exists(path)?JsonSerializer.Deserialize<Document>(File.ReadAllText(path))??throw new InvalidOperationException("Empty quest save."):new();
        if(_data.Version!=1)throw new InvalidOperationException("Unsupported quest save version.");
    }
    static T Copy<T>(T value)=>JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;
    public StoryDurableCheckpoint? Saved=>_data.Checkpoint==null?null:Copy(_data.Checkpoint);
    public bool Offering=>_data.Offering;
    public string Location => _data.Location;
    public bool HasSignal(string signal) => _data.Signals.Contains(signal);
    public void RecordSignal(string signal, string? location)
    {
        if (HasSignal(signal) && (location == null || location == Location)) return;
        var next = Copy(_data);
        next.Signals.Add(signal);
        if (location != null) next.Location = location;
        Persist(next);
    }
    public int Rewards=>_data.Rewards;
    public int RewardOperationCount=>_data.RewardOperations.Count;
    public StoryVersionedFact Read(string scope,FactDefinition fact)=>new(_data.Facts.GetValueOrDefault(fact.Id,fact.DefaultValue),_data.FactVersion);
    public void Commit(long expectedRevision,StoryDurableCheckpoint checkpoint,IReadOnlyDictionary<string,long> reads,IReadOnlyDictionary<string,bool> writes){
        if((_data.Checkpoint?.Revision??0)!=expectedRevision||checkpoint.Revision!=expectedRevision+1||
            _data.Checkpoint is {} previous&&(previous.Execution!=checkpoint.Execution||previous.Scope!=checkpoint.Scope))
            throw new InvalidOperationException("Quest checkpoint revision/identity conflict.");
        foreach(var read in reads)if(read.Value!=_data.FactVersion)throw new InvalidOperationException("Quest fact version conflict: "+read.Key);
        var next=Copy(_data);
        foreach(var write in writes){next.Facts[write.Key]=write.Value;next.FactVersion++;}
        next.Checkpoint=Copy(checkpoint);Persist(next);
    }
    public void PlaceOffering(){var next=Copy(_data);next.Offering=true;Persist(next);}
    public void GrantReward(string operationId){
        if(string.IsNullOrWhiteSpace(operationId))throw new InvalidOperationException("Reward requires its operation identity.");
        if(_data.RewardOperations.Contains(operationId))return;
        var next=Copy(_data);next.Rewards++;next.RewardOperations.Add(operationId);
        Persist(next); // Reward AND deduplication receipt are one write, before completion is acknowledged.
    }
    void Persist(Document next){
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
        byte[] bytes=JsonSerializer.SerializeToUtf8Bytes(next);
        using(var stream=new FileStream(_path+".tmp",FileMode.Create,FileAccess.Write,FileShare.None)){
            stream.Write(bytes);stream.Flush(flushToDisk:true);
        }
        File.Move(_path+".tmp",_path,overwrite:true); // Same-directory atomic replacement; one owner only.
        _data=next; // Failed writes never publish new in-memory state.
    }
}
