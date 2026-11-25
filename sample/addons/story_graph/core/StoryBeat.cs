using Godot;
using System.Linq;
namespace StoryGraphKit;
[Tool,GlobalClass]
public partial class StoryBeat : Resource
{
    public enum BeatKind {Entry,Dialogue,Choice,Condition,Actions,Finish,Relay,CallGraph}
    BeatKind _kind;
    [Export] public BeatKind Kind {get=>_kind;set{_kind=value;NotifyPropertyListChanged();}}
    [Export] public string Heading {get;set;}="New beat";
    [Export] public CharacterDefinition? Character {get;set;}
    [Export(PropertyHint.MultilineText)] public string Text {get;set;}="";
    [Export] public Godot.Collections.Array<StoryChoice> Choices {get;set;}=new();
    [Export] public FactDefinition? Condition {get;set;}
    [Export] public bool Expected {get;set;}=true;
    [Export] public StoryPredicate? Predicate {get;set;}
    [Export] public Godot.Collections.Array<StoryTextToken> TextTokens {get;set;}=new();
    [Export] public Godot.Collections.Array<StoryAction> Actions {get;set;}=new();
    /// <summary>Shares the caller’s execution and context; Finish outcomes become return ports.
    /// Completed operation segments survive later cancellation.</summary>
    [Export] public StoryGraph? CalledGraph {get;set;}
    [Export] public Godot.Collections.Array<StoryInputValue> InputValues {get;set;}=new();
    public string[] ReturnOutcomes=>CalledGraph?.Beats.Where(b=>b?.Kind==BeatKind.Finish).Select(b=>b.Outcome).Distinct().OrderBy(s=>s,System.StringComparer.Ordinal).ToArray()??System.Array.Empty<string>();
    [Export] public string Outcome {get;set;}="done";
    [Export] public string Id {get;set;}=System.Guid.NewGuid().ToString("N");
    [Export] public Vector2 EditorPosition {get;set;}
    public int OutputCount=>Kind switch{BeatKind.Finish=>0,BeatKind.Condition=>2,BeatKind.Choice=>Choices.Count,BeatKind.CallGraph=>CalledGraph==null?1:ReturnOutcomes.Length,_=>1};
    public string OutputLabel(int port)=>Kind switch{BeatKind.Condition=>port==0?"TRUE":"FALSE",BeatKind.Choice=>Choices[port]?.Text??"Assign response",BeatKind.CallGraph=>CalledGraph==null?"RETURN":ReturnOutcomes[port],_=>"NEXT"};
    public override void _ValidateProperty(Godot.Collections.Dictionary property){
        string name=property["name"].AsString();
        bool hide=name switch {
            nameof(Id) or nameof(EditorPosition)=>true,
            nameof(Character)=>Kind!=BeatKind.Dialogue,
            nameof(Text)=>Kind!=BeatKind.Dialogue,
            nameof(Choices)=>Kind!=BeatKind.Choice,
            nameof(Condition) or nameof(Expected) or nameof(Predicate)=>Kind!=BeatKind.Condition,
            nameof(TextTokens)=>Kind!=BeatKind.Dialogue,
            nameof(Actions)=>Kind!=BeatKind.Actions,
            nameof(Outcome)=>Kind!=BeatKind.Finish,
            nameof(CalledGraph) or nameof(InputValues)=>Kind!=BeatKind.CallGraph,
            _=>false
        };
        if(hide)property["usage"]=(int)PropertyUsageFlags.Storage;
    }
}
