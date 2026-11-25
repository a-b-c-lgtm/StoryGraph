using Godot;
using System.Collections.Generic;
namespace StoryGraphKit.Editor;
// Authored scenes stay in logical pixels. Scale their native theme/overrides
// once for the editor's display scale, never the game viewport's stretch mode.
internal static class EditorUiScale
{
    public static void Theme(Control root,float scale){
        if(Mathf.IsEqualApprox(scale,1))return;
        var theme=(Theme)root.Theme.Duplicate(true);root.Theme=theme;
        theme.DefaultFontSize=Mathf.RoundToInt(theme.DefaultFontSize*scale);
        var seen=new HashSet<ulong>();
        foreach(var property in theme.GetPropertyList()){
            string name=property["name"].AsString();var value=theme.Get(name);
            if((name.Contains("/font_sizes/")||name.Contains("/constants/"))&&value.VariantType==Variant.Type.Int)theme.Set(name,Mathf.RoundToInt(value.AsInt32()*scale));
            if(value.VariantType!=Variant.Type.Object||value.AsGodotObject() is not StyleBoxFlat style||!seen.Add(style.GetInstanceId()))continue;
            foreach(var entry in style.GetPropertyList()){
                string key=entry["name"].AsString();
                if(!key.StartsWith("content_margin_")&&!key.StartsWith("corner_radius_")&&!key.StartsWith("border_width_")&&key!="shadow_size"&&key!="shadow_offset")continue;
                var original=style.Get(key);
                if(original.VariantType==Variant.Type.Int)style.Set(key,Mathf.RoundToInt(original.AsInt32()*scale));
                else if(original.VariantType==Variant.Type.Float)style.Set(key,original.AsDouble()*scale);
                else if(original.VariantType==Variant.Type.Vector2)style.Set(key,original.AsVector2()*scale);
            }
        }
    }
    public static void Controls(Node node,float scale){
        if(Mathf.IsEqualApprox(scale,1))return;
        if(node is Control control){
            control.CustomMinimumSize*=scale;
            if(control is SplitContainer split){var offsets=split.SplitOffsets;for(int i=0;i<offsets.Length;i++)offsets[i]=Mathf.RoundToInt(offsets[i]*scale);split.SplitOffsets=offsets;}
            if(control is GraphEdit graph){graph.MinimapSize*=scale;graph.ConnectionLinesThickness*=scale;}
            foreach(var property in control.GetPropertyList()){
                string name=property["name"].AsString();
                if(!name.StartsWith("theme_override_font_sizes/")&&!name.StartsWith("theme_override_constants/"))continue;
                var value=control.Get(name);if(value.VariantType==Variant.Type.Int)control.Set(name,Mathf.RoundToInt(value.AsInt32()*scale));
            }
        }
        foreach(var child in node.GetChildren())Controls(child,scale);
    }
}
