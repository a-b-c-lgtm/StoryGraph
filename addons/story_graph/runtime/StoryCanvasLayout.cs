using Godot;
using System;
namespace StoryGraphKit;
/// <summary>Optional design-canvas scaling/centering. Empty Surfaces does no work; native Godot containers
/// remain the default. Responds only to viewport resize and explicit Arrange calls, never each frame.</summary>
[Tool,GlobalClass]
public partial class StoryCanvasLayout : Node
{
    [Export] public bool Enabled {get;set;}=true;
    [Export] public Vector2 DesignSize {get;set;}=new(1280,720);
    [Export] public Godot.Collections.Array<Control> Surfaces {get;set;}=new();
    bool _bound;
    public override void _Ready(){if(Engine.IsEditorHint()||!Enabled||Surfaces.Count==0)return;GetViewport().SizeChanged+=Arrange;_bound=true;Arrange();}
    public void Arrange(){if(!Enabled||Surfaces.Count==0)return;if(DesignSize.X<=0||DesignSize.Y<=0)throw new InvalidOperationException("Design size must be positive.");var size=GetViewport().GetVisibleRect().Size;float scale=Mathf.Min(size.X/DesignSize.X,size.Y/DesignSize.Y);foreach(var surface in Surfaces){surface.SetAnchorsPreset(Control.LayoutPreset.TopLeft);surface.Size=DesignSize;surface.Scale=Vector2.One*scale;surface.Position=(size-DesignSize*scale)/2;}}
    public override void _ExitTree(){if(_bound)GetViewport().SizeChanged-=Arrange;_bound=false;}
}
