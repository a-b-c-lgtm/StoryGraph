using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
namespace StoryGraphKit;
/// <summary>
/// Maps reusable resource identities to scene-specific nodes. A graph can reference the same Beacon
/// identity in several scenes, while each scene binds it to its own light. Providers call Resolve;
/// this node does not implement those effects or select which provider receives a command.
/// Targets must belong to the configured scene scope; duplicate or missing identities fail validation.
/// </summary>
[Tool,GlobalClass]
public partial class StoryBindings : Node,ISerializationListener
{
    [Export] public Godot.Collections.Array<StorySceneBinding> Entries {get;set;}=new();
    /// <summary>Optional discovery root. Bindings register/unregister as nodes enter/exit this subtree.</summary>
    [Export] public Node? Root {get;set;}
    public event Action? Changed;
    // The native node and clean flag survive reload, but this managed lookup does not.
    public void OnBeforeSerialize(){_dirty=true;_resolved.Clear();}
    public void OnAfterDeserialize(){_dirty=true;_resolved.Clear();}
    public IEnumerable<StorySceneBinding> Members {get{if(_dirty)Refresh();return _resolved.Values;}}
    readonly Dictionary<string,StorySceneBinding> _resolved=new();bool _dirty=true;
    public override void _Ready(){if(Engine.IsEditorHint())return;Scope??=Root??GetParent();StorySceneBinding.Entered+=BindingChanged;StorySceneBinding.Exited+=BindingChanged;Refresh();}
    public override void _ExitTree(){StorySceneBinding.Entered-=BindingChanged;StorySceneBinding.Exited-=BindingChanged;_resolved.Clear();}
    void BindingChanged(StorySceneBinding binding){if(Scope!=null&&(binding==Scope||Scope.IsAncestorOf(binding))){_dirty=true;Changed?.Invoke();}}
    public void Refresh(){
        _resolved.Clear();var scope=Root??Scope??GetParent();var all=new List<StorySceneBinding>();all.AddRange(Entries);
        foreach(var node in StorySceneValidation.Nodes(scope))if(node is StorySceneBinding binding&&!all.Contains(binding))all.Add(binding);
        foreach(var binding in all){if(binding==null||binding.Id.Length==0)throw new InvalidOperationException("Assign an identity to every story binding.");if(!_resolved.TryAdd(binding.Id,binding))throw new InvalidOperationException("Duplicate scene binding: "+binding.Id);}
        _dirty=false;
    }
    public Node? Scope {get;set;}
    public List<string> Errors(Node scope){
        var errors=new List<string>();var seen=new HashSet<string>();
        var entries=new List<StorySceneBinding>(Entries);foreach(var node in StorySceneValidation.Nodes(Root??scope))if(node is StorySceneBinding discovered&&!entries.Contains(discovered))entries.Add(discovered);
        foreach(var binding in entries){
            if(binding==null||binding.Id.Length==0){errors.Add("Assign an identity to every story binding.");continue;}
            if(!seen.Add(binding.Id))errors.Add("Duplicate scene binding: "+binding.Id);
            if(binding.Target==null||binding.Target!=scope&&!scope.IsAncestorOf(binding.Target))errors.Add("Missing or out-of-scene target: "+binding.Id);
        }return errors;
    }
    public bool TryResolve(string id,out Node? target){if(_dirty)Refresh();target=null;if(!_resolved.TryGetValue(id,out var binding)||!IsInstanceValid(binding)||!IsInstanceValid(binding.Target))return false;target=binding.Target;return target!=null&&(Scope==null||target==Scope||Scope.IsAncestorOf(target));}
    public Node Resolve(string id){
        if(_dirty)Refresh();
        if(!_resolved.TryGetValue(id,out var binding)||binding.Target is not {} target||!IsInstanceValid(target)||Scope!=null&&target!=Scope&&!Scope.IsAncestorOf(target))throw new InvalidOperationException("Missing, ambiguous or out-of-scene binding: "+id);
        return target;
    }
    public T Resolve<T>(string id) where T:Node=>Resolve(id) as T??throw new InvalidOperationException("Binding "+id+" must be "+typeof(T).Name);
}
