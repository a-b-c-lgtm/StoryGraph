using Godot;
namespace StoryGraphKit;
/// <summary>One argument on a Call Graph beat or root CutsceneDefinition.</summary>
[Tool,GlobalClass]
public partial class StoryInputValue : Resource
{
    [Export] public StoryInput Input {get;set;}=null!;
    [Export] public StoryArgument Value {get;set;}=new();
}
