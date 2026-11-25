using Godot;
using System;
using System.Collections.Generic;
namespace StoryGraphKit;
/// <summary>Canonical fact identities. Index once at bind/first read; repeated checked reads do not
/// marshal the Godot array. Call Refresh after programmatically replacing elements in place.</summary>
[Tool,GlobalClass]
public partial class FactCatalog : Resource
{
    Godot.Collections.Array<FactDefinition> _facts=new();
    HashSet<FactDefinition>? _canonical;readonly Dictionary<string,FactDefinition> _ids=new(StringComparer.Ordinal);int _indexedCount;
    [Export] public Godot.Collections.Array<FactDefinition> Facts {get=>_facts;set{_facts=value;_canonical=null;}}
    public List<string> Errors(){var errors=new List<string>();var ids=new HashSet<string>();foreach(var fact in Facts)if(fact==null||string.IsNullOrWhiteSpace(fact.Id)||!ids.Add(fact.Id))errors.Add("Fact catalog has missing definitions, empty IDs or duplicate IDs.");return errors;}
    public void Refresh(){var errors=Errors();if(errors.Count>0)throw new InvalidOperationException(string.Join("\n",errors));_canonical=new(Facts,ReferenceEqualityComparer.Instance);_ids.Clear();foreach(var fact in Facts)_ids.Add(fact.Id,fact);_indexedCount=Facts.Count;}
    public bool Contains(FactDefinition fact){if(_canonical==null||_indexedCount!=Facts.Count)Refresh();return fact!=null&&_canonical!.Contains(fact);}
    public FactDefinition? Find(string id){if(_canonical==null||_indexedCount!=Facts.Count)Refresh();return _ids.GetValueOrDefault(id);}
    public void Require(FactDefinition fact){if(!Contains(fact))throw new InvalidOperationException("Fact is not a canonical member of this catalog: "+fact?.Id);}
}
