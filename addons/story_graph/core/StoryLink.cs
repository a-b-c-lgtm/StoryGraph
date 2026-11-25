using Godot;
namespace StoryGraphKit;
[Tool,GlobalClass]
public partial class StoryLink : Resource
{
    [Export] public string From {get;set;}="";
    [Export] public int Port {get;set;}
    [Export] public string ResponseId {get;set;}="";
    [Export] public string To {get;set;}="";
}
