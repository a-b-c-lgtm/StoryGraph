using Godot;
namespace StoryGraphKit;
[Tool,GlobalClass]
public partial class StoryTextToken : Resource
{
    [Export] public string Placeholder {get;set;}="";
    [Export] public new StoryCall Call {get;set;}=null!;
}
