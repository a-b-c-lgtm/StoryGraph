using Godot;
using System;
using System.Linq;
using System.Text;
using System.Collections.Generic;
namespace StoryGraphKit.Editor;
// Compare authored storage, excluding Godot's generated subresource bookkeeping.
internal static class GraphFingerprint
{
    public static string Of(StoryGraph graph){var text=new StringBuilder();var visiting=new HashSet<ulong>();ResourceValue(graph,true);return text.ToString();
        void ResourceValue(Resource resource,bool root=false){
            if(!root&&resource is StoryGraph){text.Append("GRAPH REF:").Append(resource.ResourcePath.Length>0?resource.ResourcePath:resource.GetInstanceId().ToString()).Append(';');return;}
            if(!root&&resource.ResourcePath.Length>0&&!resource.ResourcePath.Contains("::")){text.Append("REF:").Append(resource.ResourcePath).Append(';');return;}
            if(!visiting.Add(resource.GetInstanceId())){text.Append("CYCLE;");return;}
            text.Append(resource.GetScript().AsGodotObject() is Script script?script.ResourcePath:resource.GetClass().ToString()).Append('{');
            foreach(var property in resource.GetPropertyList().OrderBy(p=>p["name"].AsString(),StringComparer.Ordinal)){
                string name=property["name"].AsString();if((property["usage"].AsInt64()&(long)PropertyUsageFlags.Storage)==0||name is "script" or "resource_path" or "resource_scene_unique_id")continue;
                text.Append(name.Length).Append(':').Append(name).Append('=');Value(resource.Get(name));
            }text.Append('}');visiting.Remove(resource.GetInstanceId());
        }
        void Value(Variant value){
            if(value.VariantType==Variant.Type.Object){if(value.AsGodotObject() is Resource resource)ResourceValue(resource);else text.Append("null;");}
            else if(value.VariantType==Variant.Type.Array){text.Append('[');foreach(var item in value.AsGodotArray())Value(item);text.Append(']');}
            else if(value.VariantType==Variant.Type.Dictionary){text.Append('{');var dictionary=value.AsGodotDictionary();foreach(var key in dictionary.Keys.OrderBy(k=>k.ToString(),StringComparer.Ordinal)){Value(key);Value(dictionary[key]);}text.Append('}');}
            else {string s=value.ToString();text.Append((int)value.VariantType).Append(':').Append(s.Length).Append(':').Append(s).Append(';');}
        }
    }
}
