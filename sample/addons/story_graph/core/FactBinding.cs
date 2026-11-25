using Godot;
namespace StoryGraphKit;
[Tool,GlobalClass]
public partial class FactBinding : Resource
{
    public enum Permission {ReadOnly,ReadWrite}
    [Export] public FactDefinition Fact {get;set;}=null!;
    [Export] public Permission Access {get;set;}
}
