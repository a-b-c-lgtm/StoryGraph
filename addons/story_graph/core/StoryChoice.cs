using Godot;
namespace StoryGraphKit;
[Tool,GlobalClass]
public partial class StoryChoice : Resource
{
    [Export] public string Id {get;set;}=System.Guid.NewGuid().ToString("N");
    [Export] public string Text {get;set;}="New response";
    [Export] public FactDefinition? Condition {get;set;}
    [Export] public bool Expected {get;set;}=true;
    public override void _ValidateProperty(Godot.Collections.Dictionary property){if(property["name"].AsString()==nameof(Id))property["usage"]=(int)PropertyUsageFlags.Storage;}
}
