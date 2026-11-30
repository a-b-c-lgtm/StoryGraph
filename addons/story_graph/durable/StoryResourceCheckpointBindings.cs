using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
namespace StoryGraphKit;

/// <summary>Why the runtime used a baked revision or calculated it live.</summary>
public enum StoryRevisionLookupStatus
{
    Baked,
    LiveOutsideExport,
    LiveByConfiguration,
    IneligibleResource,
    DetachedResource,
    IndexMissing,
    UnsupportedFormat,
    MalformedIndex,
    EntryMissing,
}

/// <summary>The effective revision and the outcome of checking exported metadata.</summary>
public sealed record StoryRevisionInspection(
    string ResourcePath, string? IndexPath, StoryRevisionLookupStatus Status, string Revision);

/// <summary>Default resource codec. Paths identify authored resources, never live scene objects.
/// Supply identity/resolution callbacks for baked entities or consumer resources without authored paths.</summary>
public sealed class StoryResourceCheckpointBindings : IStoryCheckpointBindings
{
    readonly Func<Resource,string> _identity;readonly Func<string,Resource> _resolve;
    readonly bool _useExportedRevisions;
    internal bool UsesExportedRevisions => _useExportedRevisions;
    internal static bool UsesDefaultExportedRevisions =>
        OS.HasFeature("template") && ProjectSettings.GetSetting("story_graph/durability/use_exported_revisions", true).AsBool();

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

    internal string? BakedRevision(StoryGraph graph) => _useExportedRevisions ? StoryExportedRevisions.Find(graph) : null;

    public string Revision(StoryGraph graph)
    {
        if (_useExportedRevisions)
        {
            string? baked;
            using (Diagnostics.StoryProfiler.Measure("baked revision lookup", graph))
                baked = StoryExportedRevisions.Find(graph);
            if (baked != null) return baked;
        }
        using var timing = Diagnostics.StoryProfiler.Measure("live revision calculation", graph);
        return ComputeRevision(graph);
    }

    /// <summary>Explain which revision these bindings use for a loaded graph. A fallback calculates
    /// the live hash, so call on the Godot owner thread from debug tooling rather than per frame.</summary>
    public StoryRevisionInspection InspectRevision(StoryGraph graph)
    {
        string? index = null;
        string? baked = null;
        var status = OS.HasFeature("template")
            ? StoryRevisionLookupStatus.LiveByConfiguration
            : StoryRevisionLookupStatus.LiveOutsideExport;
        if (_useExportedRevisions) baked = StoryExportedRevisions.Find(graph, out index, out status);
        return new(graph.ResourcePath, index, status, baked ?? ComputeRevision(graph));
    }

    /// <summary>Read the raw index for a graph path from the currently mounted export.
    /// Returns null if the path is ineligible or the export has no index for it.</summary>
    public static string? ReadExportedRevisionIndex(string graphResourcePath)
    {
        if (!StoryExportedRevisions.ValidPath(graphResourcePath)) return null;
        string index = StoryExportedRevisions.IndexPath(graphResourcePath);
        return Godot.FileAccess.FileExists(index) ? Godot.FileAccess.GetFileAsString(index) : null;
    }

    // IgnoreDeep loads saved content without disturbing the editor cache but
    // can create multiple instances of the same external resource. Intern its
    // paths to reproduce the reference order of the game's normal cached load.
    internal static string BakeRevision(StoryGraph graph) => ComputeRevision(graph, internPaths: true);

    internal const string RevisionAlgorithm = "2";

    static string ComputeRevision(StoryGraph graph, bool internPaths = false)
    {
        string revision = "";
        foreach (var _ in HashRevision(graph, internPaths, value => revision = value)) { }
        return revision;
    }

    internal IEnumerable<int> PrepareRevision(StoryGraph graph, Action<string> completed)
    {
        if (_useExportedRevisions && StoryExportedRevisions.Find(graph) is {} baked)
        {
            completed(baked);
            yield return 0;
            yield break;
        }
        foreach (var step in HashRevision(graph, false, completed)) yield return step;
    }

    static IEnumerable<int> HashRevision(StoryGraph graph, bool internPaths, Action<string> completed)
    {
        var seen = new Dictionary<object, int>();
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes, Encoding.UTF8, leaveOpen: true);
        writer.Write("StoryGraph revision " + RevisionAlgorithm);

        IEnumerable<int> ResourceValue(Resource resource)
        {
            object key = internPaths && resource.ResourcePath is { Length: > 0 } path ? path : resource;
            if (seen.TryGetValue(key, out int index))
            {
                writer.Write((byte)1);
                writer.Write(index);
                yield break;
            }
            seen.Add(key, seen.Count);
            writer.Write((byte)2);
            writer.Write(resource.GetType().FullName!);
            foreach (string name in StoryNativeValues.StoredNames(resource).OrderBy(name => name, StringComparer.Ordinal))
            {
                if (name is "resource_path" or "resource_scene_unique_id" or "EditorPosition") continue;
                writer.Write(true);
                writer.Write(name);
                using var value = resource.Get(name);
                foreach (var step in Value(value)) yield return step;
                yield return 0;
            }
            writer.Write(false);
        }

        IEnumerable<int> Value(Variant value)
        {
            writer.Write((int)value.VariantType);
            switch (value.VariantType)
            {
                case Variant.Type.Object:
                    if (value.AsGodotObject() is Resource resource)
                    {
                        foreach (var step in ResourceValue(resource)) yield return step;
                    }
                    else if (value.AsGodotObject() != null) throw new InvalidOperationException("Live object in durable content.");
                    else writer.Write((byte)0);
                    break;
                case Variant.Type.Array:
                    foreach (var item in StoryNativeValues.Items(value))
                    {
                        writer.Write(true);
                        foreach (var step in Value(item)) yield return step;
                        yield return 0;
                    }
                    writer.Write(false);
                    break;
                case Variant.Type.Dictionary:
                    foreach (var (key, item) in StoryNativeValues.OrderedPairs(value))
                    {
                        writer.Write(true);
                        foreach (var step in Value(key)) yield return step;
                        foreach (var step in Value(item)) yield return step;
                        yield return 0;
                    }
                    writer.Write(false);
                    break;
                case Variant.Type.Nil:
                    break;
                case Variant.Type.Bool:
                    writer.Write(value.AsBool());
                    break;
                case Variant.Type.Int:
                    writer.Write(value.AsInt64());
                    break;
                case Variant.Type.Float:
                    writer.Write(value.AsDouble());
                    break;
                case Variant.Type.String:
                    writer.Write(value.AsString());
                    break;
                case Variant.Type.Rid:
                case Variant.Type.Callable:
                case Variant.Type.Signal:
                    throw new InvalidOperationException("Live handle in durable content: " + value.VariantType);
                default:
                    byte[] native = GD.VarToBytes(value);
                    writer.Write(native.Length);
                    writer.Write(native);
                    break;
            }
        }

        foreach (var step in ResourceValue(graph)) yield return step;
        writer.Flush();
        completed(Convert.ToHexString(SHA256.HashData(bytes.GetBuffer().AsSpan(0, checked((int)bytes.Length)))));
    }

    // The version and type prefix identify the entire payload. Text and resource identities
    // occupy the rest of the string, so they need no escaping or delimiter restrictions.
    const string ArgumentVersion = "a1:";
    const NumberStyles RealStyle = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint |
        NumberStyles.AllowExponent;

    public string Encode(StoryArgument argument)
    {
        if (argument.Input != null) throw new InvalidOperationException("Encode resolved arguments only.");
        return ArgumentVersion + (argument.Kind switch
        {
            StoryArgument.ValueKind.Text => "t:" + argument.Text,
            StoryArgument.ValueKind.Number => "n:" + FormatNumber(argument.Number),
            StoryArgument.ValueKind.Integer => "i:" + argument.Integer.ToString(CultureInfo.InvariantCulture),
            StoryArgument.ValueKind.Boolean => argument.Boolean ? "b:1" : "b:0",
            StoryArgument.ValueKind.Reference => "r:" + ResourceIdentity(argument),
            StoryArgument.ValueKind.Vector => $"v:{FormatComponent(argument.Vector.X)},{FormatComponent(argument.Vector.Y)}",
            StoryArgument.ValueKind.Colour => $"c:{FormatComponent(argument.Colour.R)},{FormatComponent(argument.Colour.G)}," +
                $"{FormatComponent(argument.Colour.B)},{FormatComponent(argument.Colour.A)}",
            _ => throw new InvalidOperationException("Unsupported durable value."),
        });
    }

    public StoryArgument Decode(string encoded)
    {
        if (!encoded.StartsWith(ArgumentVersion, StringComparison.Ordinal) || encoded.Length < 5 || encoded[4] != ':')
            throw new InvalidOperationException("Invalid or unsupported durable argument encoding.");

        var payload = encoded.AsSpan(5);
        switch (encoded[3])
        {
            case 't':
                return new() { Kind = StoryArgument.ValueKind.Text, Text = payload.ToString() };
            case 'n':
                if (!double.TryParse(payload, RealStyle, CultureInfo.InvariantCulture, out double number) ||
                    !double.IsFinite(number)) throw InvalidArgument();
                return new() { Kind = StoryArgument.ValueKind.Number, Number = number };
            case 'i':
                if (!int.TryParse(payload, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int integer))
                    throw InvalidArgument();
                return new() { Kind = StoryArgument.ValueKind.Integer, Integer = integer };
            case 'b':
                if (!payload.SequenceEqual("0") && !payload.SequenceEqual("1")) throw InvalidArgument();
                return new() { Kind = StoryArgument.ValueKind.Boolean, Boolean = payload[0] == '1' };
            case 'r':
                if (payload.IsWhiteSpace()) throw InvalidArgument();
                var reference = _resolve(payload.ToString());
                return new() { Kind = StoryArgument.ValueKind.Reference, Reference = reference, ResourceTypes = reference.GetType().Name };
            case 'v':
                Span<float> vector = stackalloc float[2];
                ParseComponents(payload, vector);
                return new() { Kind = StoryArgument.ValueKind.Vector, Vector = new(vector[0], vector[1]) };
            case 'c':
                Span<float> colour = stackalloc float[4];
                ParseComponents(payload, colour);
                return new() { Kind = StoryArgument.ValueKind.Colour, Colour = new(colour[0], colour[1], colour[2], colour[3]) };
            default:
                throw InvalidArgument();
        }
    }

    string ResourceIdentity(StoryArgument argument)
    {
        string identity = _identity(argument.Reference ?? throw new InvalidOperationException("Missing durable reference."));
        if (string.IsNullOrWhiteSpace(identity)) throw new InvalidOperationException("Empty durable reference identity.");
        return identity;
    }

    static string FormatNumber(double value)
    {
        if (!double.IsFinite(value)) throw new InvalidOperationException("Nonfinite durable argument.");
        return value.ToString("R", CultureInfo.InvariantCulture);
    }

    static string FormatComponent(float value)
    {
        if (!float.IsFinite(value)) throw new InvalidOperationException("Nonfinite durable argument.");
        return value.ToString("R", CultureInfo.InvariantCulture);
    }

    static void ParseComponents(ReadOnlySpan<char> payload, Span<float> components)
    {
        Span<System.Range> ranges = stackalloc System.Range[components.Length + 1];
        if (payload.Split(ranges, ',') != components.Length) throw InvalidArgument();
        for (int i = 0; i < components.Length; i++)
            if (!float.TryParse(payload[ranges[i]], RealStyle, CultureInfo.InvariantCulture, out components[i]) ||
                !float.IsFinite(components[i])) throw InvalidArgument();
    }

    static InvalidOperationException InvalidArgument() => new("Invalid durable argument value.");
}
