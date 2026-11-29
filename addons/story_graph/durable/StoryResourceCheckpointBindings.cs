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
    readonly bool _useExportedRevisions;

    /// <summary>Uses baked revisions in packaged games unless disabled in Project Settings.</summary>
    public StoryResourceCheckpointBindings(Func<Resource,string>? identity=null, Func<string,Resource>? resolve=null)
        : this(null, identity, resolve) { }

    /// <summary>Override baked revision lookup for packaged resources. Editor runs always use live revisions.</summary>
    public StoryResourceCheckpointBindings(bool useExportedRevisions, Func<Resource,string>? identity=null,
        Func<string,Resource>? resolve=null) : this((bool?)useExportedRevisions, identity, resolve) { }

    StoryResourceCheckpointBindings(bool? useExportedRevisions, Func<Resource,string>? identity,
        Func<string,Resource>? resolve)
    {
        _identity = identity ?? (r => r.ResourcePath.Length > 0 ? r.ResourcePath :
            throw new InvalidOperationException("Durable resource requires a stable identity: " + r.GetType().Name));
        _resolve = resolve ?? (id => GD.Load<Resource>(id) ??
            throw new InvalidOperationException("Unresolved durable resource: " + id));
        _useExportedRevisions = OS.HasFeature("template") &&
            (useExportedRevisions ?? ProjectSettings.GetSetting("story_graph/durability/use_exported_revisions", true).AsBool());
    }

    public string GraphId(StoryGraph graph)=>_identity(graph);

    public string Revision(StoryGraph graph) =>
        (_useExportedRevisions ? StoryExportedRevisions.Find(graph) : null) ?? ComputeRevision(graph);

    // IgnoreDeep loads saved content without disturbing the editor cache but
    // can create multiple instances of the same external resource. Intern its
    // paths to reproduce the reference order of the game's normal cached load.
    internal static string BakeRevision(StoryGraph graph) => ComputeRevision(graph, internPaths: true);

    static string ComputeRevision(StoryGraph graph, bool internPaths = false)
    {
        var seen = new Dictionary<object, int>();
        var text = new StringBuilder();
        void ResourceValue(Resource resource)
        {
            object key = internPaths && resource.ResourcePath is { Length: > 0 } path ? path : resource;
            if (seen.TryGetValue(key, out int index)) { text.Append("ref:").Append(index); return; }
            seen.Add(key, seen.Count);
            text.Append(resource.GetType().FullName).Append('{');
            foreach (string name in StoryNativeValues.StoredNames(resource).OrderBy(name => name, StringComparer.Ordinal))
            {
                if (name is "resource_path" or "resource_scene_unique_id" or "EditorPosition") continue;
                using var value = resource.Get(name);
                text.Append(name).Append('=');
                Value(value);
            }
            text.Append('}');
        }
        void Value(Variant value){switch(value.VariantType){case Variant.Type.Object:if(value.AsGodotObject() is Resource r)ResourceValue(r);else if(value.AsGodotObject()!=null)throw new InvalidOperationException("Live object in durable content.");else text.Append("null");break;case Variant.Type.Array:foreach(var item in StoryNativeValues.Items(value))Value(item);break;case Variant.Type.Dictionary:StoryNativeValues.VisitOrderedDictionary(value,(key,item)=>{Value(key);Value(item);});break;default:text.Append((int)value.VariantType).Append(':').Append(JsonSerializer.Serialize(value.ToString()));break;}text.Append(';');}
        ResourceValue(graph);return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }
    public sealed class ValueData {public StoryArgument.ValueKind Kind {get;set;}public string Text {get;set;}="";public double Number {get;set;}public int Integer {get;set;}public bool Boolean {get;set;}public string Reference {get;set;}="";public double[] Components {get;set;}=Array.Empty<double>();}
    public string Encode(StoryArgument argument){if(argument.Input!=null)throw new InvalidOperationException("Encode resolved arguments only.");var value=new ValueData{Kind=argument.Kind};switch(argument.Kind){case StoryArgument.ValueKind.Text:value.Text=argument.Text;break;case StoryArgument.ValueKind.Number:if(!double.IsFinite(argument.Number))throw new InvalidOperationException("Nonfinite argument.");value.Number=argument.Number;break;case StoryArgument.ValueKind.Integer:value.Integer=argument.Integer;break;case StoryArgument.ValueKind.Boolean:value.Boolean=argument.Boolean;break;case StoryArgument.ValueKind.Reference:value.Reference=_identity(argument.Reference??throw new InvalidOperationException("Missing durable reference."));if(string.IsNullOrWhiteSpace(value.Reference))throw new InvalidOperationException("Empty durable reference identity.");break;case StoryArgument.ValueKind.Vector:value.Components=new double[]{argument.Vector.X,argument.Vector.Y};break;case StoryArgument.ValueKind.Colour:value.Components=new double[]{argument.Colour.R,argument.Colour.G,argument.Colour.B,argument.Colour.A};break;default:throw new InvalidOperationException("Unsupported durable value.");}return JsonSerializer.Serialize(value);}
    public StoryArgument Decode(string encoded){var v=JsonSerializer.Deserialize<ValueData>(encoded)??throw new InvalidOperationException("Missing durable value.");if(!Enum.IsDefined(v.Kind))throw new InvalidOperationException("Unknown durable value kind.");var a=new StoryArgument{Kind=v.Kind,Text=v.Text,Number=v.Number,Integer=v.Integer,Boolean=v.Boolean};switch(v.Kind){case StoryArgument.ValueKind.Reference:a.Reference=_resolve(v.Reference);a.ResourceTypes=a.Reference.GetType().Name;break;case StoryArgument.ValueKind.Vector:if(v.Components.Length!=2)throw new InvalidOperationException("Invalid vector.");a.Vector=new((float)v.Components[0],(float)v.Components[1]);break;case StoryArgument.ValueKind.Colour:if(v.Components.Length!=4)throw new InvalidOperationException("Invalid colour.");a.Colour=new((float)v.Components[0],(float)v.Components[1],(float)v.Components[2],(float)v.Components[3]);break;}return a;}
}
