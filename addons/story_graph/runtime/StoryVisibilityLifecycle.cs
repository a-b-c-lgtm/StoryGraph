using Godot;
namespace StoryGraphKit;
/// <summary>Optional native artwork visibility on entry and story boundaries. No fact, inventory or
/// scene-transition semantics; games author the targets explicitly.</summary>
[Tool,GlobalClass]
public partial class StoryVisibilityLifecycle : StorySessionComponent
{
    [Export] public Godot.Collections.Array<CanvasItem> InitiallyHidden {get;set;}=new();
    [Export] public Godot.Collections.Array<CanvasItem> InitiallyVisible {get;set;}=new();
    [Export] public Godot.Collections.Array<CanvasItem> HideOnBegin {get;set;}=new();
    [Export] public Godot.Collections.Array<CanvasItem> HideOnEnd {get;set;}=new();
    public override void _EnterTree(){if(Engine.IsEditorHint())return;foreach(var item in InitiallyHidden)item.Hide();foreach(var item in InitiallyVisible)item.Show();}
    protected override void ConnectSession(){if(Session==null)return;Host.Began+=Begin;Host.Completed+=End;Host.Cancelled+=End;Host.Failed+=Failed;}
    void Begin(){foreach(var item in HideOnBegin)item.Hide();}
    void End(){foreach(var item in HideOnEnd)item.Hide();}
    void Failed(string error)=>End();
    protected override void DisconnectSession(){Host.Began-=Begin;Host.Completed-=End;Host.Cancelled-=End;Host.Failed-=Failed;}
}
