using Godot;
using System;
using StoryGraphKit;
namespace StoryGraphKit;
/// <summary>Bind a shared identity to a scene target; discovered by scoped StoryBindings or included explicitly in Entries.</summary>
[Tool,GlobalClass]
public partial class StorySceneBinding : Node
{
    internal static event Action<StorySceneBinding>? Entered,Exited;
    public override void _Ready(){if(!Engine.IsEditorHint())Entered?.Invoke(this);}
    public override void _ExitTree(){if(!Engine.IsEditorHint())Exited?.Invoke(this);}
    [Export(PropertyHint.ResourceType,"CharacterDefinition,StorySceneReference")] public Resource? Definition {get;set;}
    [Export] public Node? Target {get;set;}
    public string Id=>Definition switch{CharacterDefinition actor=>actor.Id,StorySceneReference reference=>reference.Id,_=>""};
    public override string[] _GetConfigurationWarnings()=>Definition==null||Target==null?new[]{"Assign a character/scene-reference definition and its target node."}:Array.Empty<string>();
}
