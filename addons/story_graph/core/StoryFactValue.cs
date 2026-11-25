using Godot;
namespace StoryGraphKit;
/// <summary>A canonical fact assignment, embedded in a consumer-owned event or effect.</summary>
[Tool,GlobalClass]
public partial class StoryFactValue : Resource
{
    [Export] public FactDefinition Fact {get;set;}=null!;
    [Export] public bool Value {get;set;}=true;
}
