using Godot;
namespace StoryGraphKit;
[Tool,GlobalClass]
public partial class StoryAction : Resource
{
    public enum ActionKind {SetFact=0,Wait=3,CallCommand=7}
    ActionKind _kind;
    [Export] public ActionKind Kind {get=>_kind;set{_kind=value;if(value==ActionKind.CallCommand&&Call==null)Call=new();NotifyPropertyListChanged();}}
    [Export] public FactDefinition? Fact {get;set;}
    [Export] public bool Value {get;set;}=true;
    [Export(PropertyHint.Range,"0,60,0.1,or_greater")] public double Seconds {get;set;}=1;
    [Export] public bool AwaitCompletion {get;set;}=true;
    [Export] public new StoryCall? Call {get;set;}
    public string Describe()=>Kind switch{ActionKind.SetFact=>$"Set {Fact?.Title??"<missing fact>"} = {Value}",ActionKind.Wait=>$"Wait({Seconds:0.##}s)",ActionKind.CallCommand=>Call?.Describe()??"Select command",_=>"Unknown action"};
    public override void _ValidateProperty(Godot.Collections.Dictionary property){
        string name=property["name"].AsString();bool hide=name switch{nameof(Fact) or nameof(Value)=>Kind!=ActionKind.SetFact,nameof(Seconds)=>Kind!=ActionKind.Wait,nameof(AwaitCompletion)=>Kind==ActionKind.SetFact,nameof(Call)=>Kind!=ActionKind.CallCommand,_=>false};
        if(hide)property["usage"]=(int)PropertyUsageFlags.Storage;
    }
}
