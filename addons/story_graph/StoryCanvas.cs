using Godot;
namespace StoryGraphKit.Editor;
[Tool]
public partial class StoryCanvas : GraphEdit
{
    public enum WireKind {Curved,Elbow,Straight}
    public WireKind Wires {get;set;}
    public override Vector2[] _GetConnectionLine(Vector2 from,Vector2 to){
        if(Wires==WireKind.Straight)return new[]{from,to};
        if(Wires==WireKind.Elbow){float middle=to.X>from.X+40?(from.X+to.X)/2:from.X+64;return new[]{from,new Vector2(middle,from.Y),new Vector2(middle,to.Y),to};}
        float handle=Mathf.Max(70,Mathf.Abs(to.X-from.X)*.5f);var a=from+Vector2.Right*handle;var b=to-Vector2.Right*handle;
        var points=new Vector2[33];for(int i=0;i<points.Length;i++){float t=i/32f,s=1-t;points[i]=s*s*s*from+3*s*s*t*a+3*s*t*t*b+t*t*t*to;}return points;
    }
}
