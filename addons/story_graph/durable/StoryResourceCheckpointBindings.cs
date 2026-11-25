using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace StoryGraphKit;
/// <summary>Default resource codec. Paths identify authored resources, never live scene objects.
/// Supply identity/resolution callbacks for baked entities or consumer resources without authored paths.</summary>
public sealed class StoryResourceCheckpointBindings : IStoryCheckpointBindings
{
    readonly Func<Resource,string> _identity;readonly Func<string,Resource> _resolve;
    public StoryResourceCheckpointBindings(Func<Resource,string>? identity=null,Func<string,Resource>? resolve=null){_identity=identity??(r=>r.ResourcePath.Length>0?r.ResourcePath:throw new InvalidOperationException("Durable resource requires a stable identity: "+r.GetType().Name));_resolve=resolve??(id=>GD.Load<Resource>(id)??throw new InvalidOperationException("Unresolved durable resource: "+id));}
    public string GraphId(StoryGraph graph)=>_identity(graph);
    public string Revision(StoryGraph graph){
        var seen=new Dictionary<Resource,int>();var text=new StringBuilder();
        void ResourceValue(Resource resource){if(seen.TryGetValue(resource,out int index)){text.Append("ref:").Append(index);return;}seen.Add(resource,seen.Count);text.Append(resource.GetType().FullName).Append('{');
            foreach(var p in resource.GetPropertyList().OrderBy(p=>p["name"].AsString(),StringComparer.Ordinal)){string name=p["name"].AsString();if((p["usage"].AsInt64()&(long)PropertyUsageFlags.Storage)==0||name is "script" or "resource_path" or "resource_scene_unique_id" or "EditorPosition")continue;text.Append(name).Append('=');Value(resource.Get(name));}text.Append('}');}
        void Value(Variant value){switch(value.VariantType){case Variant.Type.Object:if(value.AsGodotObject() is Resource r)ResourceValue(r);else if(value.AsGodotObject()!=null)throw new InvalidOperationException("Live object in durable content.");else text.Append("null");break;case Variant.Type.Array:foreach(var item in value.AsGodotArray())Value(item);break;case Variant.Type.Dictionary:var dictionary=value.AsGodotDictionary();foreach(var key in dictionary.Keys.OrderBy(k=>k.ToString(),StringComparer.Ordinal)){Value(key);Value(dictionary[key]);}break;default:text.Append((int)value.VariantType).Append(':').Append(JsonSerializer.Serialize(value.ToString()));break;}text.Append(';');}
        ResourceValue(graph);return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }
    public sealed class ValueData {public StoryArgument.ValueKind Kind {get;set;}public string Text {get;set;}="";public double Number {get;set;}public int Integer {get;set;}public bool Boolean {get;set;}public string Reference {get;set;}="";public double[] Components {get;set;}=Array.Empty<double>();}
    public string Encode(StoryArgument argument){if(argument.Input!=null)throw new InvalidOperationException("Encode resolved arguments only.");var value=new ValueData{Kind=argument.Kind};switch(argument.Kind){case StoryArgument.ValueKind.Text:value.Text=argument.Text;break;case StoryArgument.ValueKind.Number:if(!double.IsFinite(argument.Number))throw new InvalidOperationException("Nonfinite argument.");value.Number=argument.Number;break;case StoryArgument.ValueKind.Integer:value.Integer=argument.Integer;break;case StoryArgument.ValueKind.Boolean:value.Boolean=argument.Boolean;break;case StoryArgument.ValueKind.Reference:value.Reference=_identity(argument.Reference??throw new InvalidOperationException("Missing durable reference."));if(string.IsNullOrWhiteSpace(value.Reference))throw new InvalidOperationException("Empty durable reference identity.");break;case StoryArgument.ValueKind.Vector:value.Components=new double[]{argument.Vector.X,argument.Vector.Y};break;case StoryArgument.ValueKind.Colour:value.Components=new double[]{argument.Colour.R,argument.Colour.G,argument.Colour.B,argument.Colour.A};break;default:throw new InvalidOperationException("Unsupported durable value.");}return JsonSerializer.Serialize(value);}
    public StoryArgument Decode(string encoded){var v=JsonSerializer.Deserialize<ValueData>(encoded)??throw new InvalidOperationException("Missing durable value.");if(!Enum.IsDefined(v.Kind))throw new InvalidOperationException("Unknown durable value kind.");var a=new StoryArgument{Kind=v.Kind,Text=v.Text,Number=v.Number,Integer=v.Integer,Boolean=v.Boolean};switch(v.Kind){case StoryArgument.ValueKind.Reference:a.Reference=_resolve(v.Reference);a.ResourceTypes=a.Reference.GetType().Name;break;case StoryArgument.ValueKind.Vector:if(v.Components.Length!=2)throw new InvalidOperationException("Invalid vector.");a.Vector=new((float)v.Components[0],(float)v.Components[1]);break;case StoryArgument.ValueKind.Colour:if(v.Components.Length!=4)throw new InvalidOperationException("Invalid colour.");a.Colour=new((float)v.Components[0],(float)v.Components[1],(float)v.Components[2],(float)v.Components[3]);break;}return a;}
}
