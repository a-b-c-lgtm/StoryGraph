using Godot;
namespace StoryGraphKit;
/// <summary>Optional modal presentation policy. Keeps editor rendering separate from saved visibility;
/// the game authors the actual surface, shield and canvas layer.</summary>
[Tool,GlobalClass]
public partial class StoryDialogueSurface : StorySessionComponent
{
    [Export] public Control Surface {get;set;}=null!;
    [Export] public Control? InputShield {get;set;}
    [Export] public CanvasLayer? InterfaceLayer {get;set;}
    [Export] public int UiLayer {get;set;}=1;
    [Export] public bool BlockPointerInput {get;set;}
    [Export] public bool HideInEditor {get;set;}=true;
    public override void _EnterTree(){if(Engine.IsEditorHint()&&HideInEditor)Callable.From(()=>{if(IsInstanceValid(Surface)&&Surface.IsInsideTree())RenderingServer.CanvasItemSetVisible(Surface.GetCanvasItem(),false);}).CallDeferred();}
    protected override void ConnectSession(){Surface.Show();if(InterfaceLayer!=null)InterfaceLayer.Layer=UiLayer;Release();Host.Presented+=Begin;Host.ActionBeginning+=Release;Host.Released+=Release;}
    void Begin(){if(IsInstanceValid(InputShield))InputShield!.Visible=BlockPointerInput;}
    void Release(){if(IsInstanceValid(InputShield))InputShield!.Hide();}
    protected override void DisconnectSession(){Host.Presented-=Begin;Host.ActionBeginning-=Release;Host.Released-=Release;Release();}
    public override string[] _GetConfigurationWarnings()=>Surface==null?new[]{"Assign the dialogue presentation surface."}:System.Array.Empty<string>();
}
