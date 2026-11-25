using Godot;
using System;
namespace StoryGraphKit;
/// <summary>Event-driven projection of a shared condition. A custom adapter calls Session.NotifyStateChanged
/// when its committed state changes. Time or other external query changes must send the same notification.</summary>
[Tool,GlobalClass]
public partial class StoryConditionVisibility : Node
{
    [Export] public StorySession Session {get;set;}=null!;
    [Export] public StoryCondition Condition {get;set;}=null!;
    [Export] public CanvasItem Target {get;set;}=null!;
    [Export] public bool VisibleWhenTrue {get;set;}=true;
    public override void _Ready(){if(Engine.IsEditorHint())return;Session.StateChanged+=Refresh;Callable.From(Refresh).CallDeferred();}
    public void Refresh(){if(!IsInstanceValid(this)||!IsInsideTree())return;if(Session.IsBound)Target.Visible=Session.Matches(Condition)==VisibleWhenTrue;}
    public override void _ExitTree(){if(!Engine.IsEditorHint()&&IsInstanceValid(Session))Session.StateChanged-=Refresh;}
    public override string[] _GetConfigurationWarnings()=>Session==null||Condition==null||Target==null?new[]{"Assign a session, condition and target."}:Condition.Errors().ToArray();
}
