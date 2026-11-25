using Godot;
namespace StoryGraphKit;
[Tool,GlobalClass]
public partial class StoryImageContent : Resource
{
    [Export] public Texture2D Texture {get;set;}=null!;
    [Export] public string Caption {get;set;}="";
}
