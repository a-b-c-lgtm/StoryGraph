using Godot;
namespace StoryGraphKit;

[Tool,GlobalClass]
public partial class CutsceneDefinition : Resource
{
    [Export] public Godot.Collections.Array<StoryInputValue> InputValues {get;set;}=new();
    [Export] public bool AllowCancel { get; set; }
    [Export] public string Id { get; set; } = "";
    [Export] public StoryGraphKit.StoryGraph? Graph {get;set;}
    [Export] public string[] Outcomes { get; set; } = System.Array.Empty<string>();
}
