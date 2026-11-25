using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
namespace StoryGraphKit;
/// <summary>Shared persistent facts and completed startup IDs. Save committed data through Changed; no persistence policy is imposed.</summary>
[Tool,GlobalClass]
public partial class StoryState : Resource
{
    [Export] public FactCatalog? Catalog {get;set;}
    readonly Dictionary<string,bool> _facts=new();readonly HashSet<string> _completed=new();
    public event Action<FactDefinition,bool,bool,string>? FactChanged;
    public event Action? Committed;
    public IReadOnlyDictionary<string,bool> Facts=>_facts;
    public IReadOnlyCollection<string> Completed=>_completed;
    public bool Read(FactDefinition fact){Require(fact);return _facts.GetValueOrDefault(fact.Id,fact.DefaultValue);}
    public void Write(FactDefinition fact,bool value,string source){Require(fact);if(_owner!=null)throw new InvalidOperationException("Cannot mutate persistent facts outside the active story transaction.");Set(fact,value,source);Committed?.Invoke();}
    void Require(FactDefinition fact){if(Catalog==null||!Catalog.Contains(fact))throw new InvalidOperationException("Fact does not belong to this state's canonical catalog: "+fact.Title);}
    void Set(FactDefinition fact,bool value,string source){bool old=Read(fact);_facts[fact.Id]=value;if(old!=value)FactChanged?.Invoke(fact,old,value,source);}
    object? _owner;
    internal Dictionary<string,bool> Begin(object owner,FactCatalog catalog){
        if(_owner!=null)throw new InvalidOperationException("This persistent state already has an active story transaction.");
        Catalog??=catalog;if(Catalog!=catalog)throw new InvalidOperationException("Session and graph must use the same canonical fact catalog.");
        _owner=owner;return new(_facts);
    }
    internal void Commit(object owner,Dictionary<string,bool> values,string completed,string source){
        if(_owner!=owner)throw new InvalidOperationException("This session does not own the story transaction.");
        foreach(var fact in Catalog!.Facts)if(values.TryGetValue(fact.Id,out bool value))Set(fact,value,source);
        if(completed.Length>0)_completed.Add(completed);_owner=null;Committed?.Invoke();
    }
    internal void Rollback(object owner){if(_owner==owner)_owner=null;}
    public bool HasCompleted(string id)=>_completed.Contains(id);
    /// <summary>Restore only committed data, before a session starts. Reject unknown identities.</summary>
    public void Restore(IReadOnlyDictionary<string,bool> facts,IEnumerable<string> completed){
        if(_owner!=null)throw new InvalidOperationException("Cannot restore while a story is running.");
        if(Catalog==null||facts.Keys.Any(id=>!Catalog.Facts.Any(f=>f.Id==id)))throw new InvalidOperationException("Save contains unknown facts.");
        _facts.Clear();foreach(var pair in facts)_facts.Add(pair.Key,pair.Value);_completed.Clear();foreach(var id in completed)_completed.Add(id);Committed?.Invoke();
    }
}
