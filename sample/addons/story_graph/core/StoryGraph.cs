using Godot;
namespace StoryGraphKit;
[Tool,GlobalClass]
public partial class StoryGraph : Resource
{
    [Export] public string Title {get;set;}="New story";
    [Export(PropertyHint.MultilineText)] public string Description {get;set;}="";
    [Export] public FactCatalog Catalog {get;set;}=null!;
    [Export] public Godot.Collections.Array<StoryInput> Inputs {get;set;}=new();
    [Export] public Godot.Collections.Array<FactBinding> FactAccess {get;set;}=new();
    [Export] public Godot.Collections.Array<CharacterDefinition> Cast {get;set;}=new();
    [Export] public Godot.Collections.Array<StoryBeat> Beats {get;set;}=new();
    [Export] public Godot.Collections.Array<StoryLink> Links {get;set;}=new();
    public int OutputPort(StoryLink link){
        StoryBeat? source=null;foreach(var beat in Beats)if(beat?.Id==link.From){source=beat;break;}
        return OutputPort(link, source);
    }

    internal static int OutputPort(StoryLink link, StoryBeat? source)
    {
        if(source?.Kind==StoryBeat.BeatKind.CallGraph)return System.Array.IndexOf(source.ReturnOutcomes,link.ResponseId);
        if(source?.Kind!=StoryBeat.BeatKind.Choice)return link.Port;
        for(int i=0;i<source.Choices.Count;i++)if(source.Choices[i]?.Id==link.ResponseId)return i;
        return -1;
    }
}
