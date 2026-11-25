using Godot;
namespace StoryGraphKit;
[Tool,GlobalClass]
public partial class FactDefinition : Resource
{
    [Export] public string Id {get;set;}=System.Guid.NewGuid().ToString("N");
    [Export] public string Title {get;set;}="New fact";
    [Export(PropertyHint.MultilineText)] public string Description {get;set;}="";
    [Export] public bool DefaultValue {get;set;}
}
