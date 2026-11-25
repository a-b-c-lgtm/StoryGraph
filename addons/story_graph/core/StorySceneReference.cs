using Godot;
namespace StoryGraphKit;
/// <summary>Game-neutral scene binding identity. Consumers may derive resources with their own metadata.</summary>
[Tool,GlobalClass]
public partial class StorySceneReference : Resource
{
    [Export] public string Id {get;set;}="";
}
