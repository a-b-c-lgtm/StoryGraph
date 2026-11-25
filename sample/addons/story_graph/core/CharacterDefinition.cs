using Godot;
namespace StoryGraphKit;
[Tool,GlobalClass]
public partial class CharacterDefinition : Resource
{
    [Export] public string Id {get;set;}=System.Guid.NewGuid().ToString("N");
    [Export] public string DisplayName {get;set;}="New character";
    [Export] public Texture2D? Portrait {get;set;}
}
