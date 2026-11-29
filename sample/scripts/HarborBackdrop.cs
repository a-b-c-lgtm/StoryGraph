using Godot;

namespace SignalHouseSample;

public partial class HarborBackdrop : Node2D
{
    [Export] public bool Lighthouse { get; set; }
    bool _repaired;

    public void ShowRepair(bool repaired)
    {
        _repaired = repaired;
        QueueRedraw();
    }

    public override void _Draw()
    {
        DrawRect(new Rect2(0, 0, 330, 260), new Color("#163a54"));
        DrawRect(new Rect2(0, 180, 330, 80), new Color("#225e73"));
        DrawRect(new Rect2(0, 221, 330, 39), new Color("#14384a"));
        DrawCircle(new Vector2(273, 49), 22, new Color("#ecd6a5"));
        if (Lighthouse)
        {
            DrawRect(new Rect2(137, 94, 55, 124), new Color("#e4d6bc"));
            DrawRect(new Rect2(137, 140, 55, 24), new Color("#ab5146"));
            DrawRect(new Rect2(130, 68, 70, 36), new Color("#883d3b"));
            if (_repaired) DrawColoredPolygon(new Vector2[] { new(172, 82), new(330, 48), new(330, 119) }, new Color("#f3d28282"));
            DrawRect(new Rect2(150, 75, 29, 18), new Color(_repaired ? "#ffdc7b" : "#473b45"));
        }
        else
        {
            DrawRect(new Rect2(0, 158, 194, 22), new Color("#ad8360"));
            DrawRect(new Rect2(55, 180, 12, 56), new Color("#745645"));
            DrawRect(new Rect2(156, 180, 12, 56), new Color("#745645"));
            DrawColoredPolygon(new Vector2[] { new(195, 198), new(302, 198), new(284, 225), new(212, 225) }, new Color("#b45b47"));
            DrawRect(new Rect2(227, 178, 41, 20), new Color("#e4d6bc"));
        }
    }
}
