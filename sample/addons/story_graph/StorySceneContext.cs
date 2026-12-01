using Godot;
using System;
using System.Collections.Generic;
using System.Linq;


namespace StoryGraphKit.Editor;

internal sealed class StorySceneContext
{
    public Node? Root {get;}
    public List<StoryInvocation> Invocations {get;}=new();
    public bool Available=>Root!=null&&GodotObject.IsInstanceValid(Root);
    public string ScenePath {get;}
    public string Name {get;}
    public StorySceneContext(Node? root,IEnumerable<Resource>? schedule=null){
        Root=root;ScenePath=root?.SceneFilePath??"";Name=root?.Name.ToString()??"No scene open";
        if(root==null)return;
        Invocations.AddRange(StoryHostIntegration.Current.Discover(root,schedule));
        foreach(var invocation in Invocations.ToArray()){
            var seen=new HashSet<StoryGraph>();
            void Expand(StoryGraph graph,string path){
                if(!seen.Add(graph))return;
                foreach(var call in graph.Beats.Where(b=>b?.Kind==StoryBeat.BeatKind.CallGraph&&b.CalledGraph!=null)){
                    string label=path+" → "+graph.Title+" / "+call.Heading;
                    Invocations.Add(invocation with {NestedGraph=call.CalledGraph,Label=label});Expand(call.CalledGraph!,label);
                }
            }
            Expand(invocation.Graph!,invocation.Label);
        }
    }
    public List<string> Errors(StoryInvocation invocation){
        if(invocation.Graph is not {} graph)return new(){"The invocation no longer has a graph. Refresh the scene context."};
        if(invocation.Definition.Graph is not {} rootGraph)return new(){"The invoking definition no longer has a graph. Refresh the scene context."};
        var errors=GraphValidator.Errors(rootGraph);
        if(invocation.Source!=null&&!GodotObject.IsInstanceValid(invocation.Source))errors.Add("The invoking node was removed. Refresh the scene context.");
        if(!Available){errors.Add("The authoring scene is closed. Open it again before validating bindings.");return errors;}
        errors.AddRange(StorySceneValidation.Errors(rootGraph,Root!,invocation.Session));
        if(invocation.NestedGraph!=null){
            if(!StoryGraphCalls.Graphs(rootGraph).Contains(graph))errors.Add("The calling graph changed. Refresh the scene context.");
            // Opening a child rehearses it directly, without its parent's guards.
            errors.AddRange(StorySceneValidation.Errors(graph,Root!,invocation.Session));
        }
        foreach(var beat in rootGraph.Beats)if(beat?.Kind==StoryBeat.BeatKind.Finish&&!invocation.Definition.Outcomes.Contains(beat.Outcome))errors.Add("Undeclared outcome: "+beat.Outcome);
        return errors.Distinct().ToList();
    }
    public static Resource[] LoadSchedule()=>StoryHostIntegration.Current.LoadSchedule();

}
internal sealed record StoryGraphAsset(string Path, string Title, StoryGraph? Graph = null);
internal static class StoryGraphAssets
{
    const string GraphScript = "res://addons/story_graph/core/StoryGraph.cs";

    static bool GraphType(string path, Dictionary<string, bool> scripts)
    {
        if (scripts.TryGetValue(path, out bool result)) return result;
        result = path == GraphScript;
        if (!result && ResourceLoader.Exists(path) && ResourceLoader.Load(path) is Script script)
        {
            var seen = new HashSet<ulong>();
            for (Script? current = script; current != null && seen.Add(current.GetInstanceId()); current = current.GetBaseScript())
                if (current.ResourcePath == GraphScript) { result = true; break; }
        }
        scripts[path] = result;
        return result;
    }
    static string DependencyPath(string dependency)
    {
        int index = dependency.LastIndexOf("res://", StringComparison.Ordinal);
        if (index >= 0) return dependency[index..];
        string identity = dependency.Split("::")[0];
        if (identity.StartsWith("uid://", StringComparison.Ordinal))
        {
            long id = ResourceUid.TextToId(identity);
            if (ResourceUid.HasId(id)) return ResourceUid.GetIdPath(id);
        }
        return identity;
    }
    internal static bool Candidate(string path, Dictionary<string, bool> scripts)
    {
        var dependencies = ResourceLoader.GetDependencies(path).Select(DependencyPath).ToArray();
        return dependencies.Contains(GraphScript, StringComparer.Ordinal) || dependencies.Any(dependency =>
            (dependency.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ||
             dependency.EndsWith(".gd", StringComparison.OrdinalIgnoreCase)) && GraphType(dependency, scripts));
    }

    public static StoryGraphAsset[] Find()
    {
        var found = new Dictionary<string, StoryGraphAsset>(StringComparer.Ordinal);
        var scripts = new Dictionary<string, bool>(StringComparer.Ordinal);
        void Scan(string path)
        {
            if (path != "res://" && FileAccess.FileExists(path + "/.gdignore")) return;
            string prefix = path.EndsWith('/') ? path : path + "/";
            foreach (string file in DirAccess.GetFilesAt(path))
            {
                string extension = file.GetExtension().ToLowerInvariant();
                if (extension is not ("tres" or "res" or "tscn" or "scn")) continue;
                string resource = prefix + file;
                if (!Candidate(resource, scripts)) continue;

                if (extension is "tres" or "tscn" && StoryGraphTextCatalog.Read(resource, script => GraphType(script, scripts)) is {} declarations)
                {
                    foreach (var asset in declarations) found.TryAdd(asset.Path, asset);
                    continue;
                }

                // Never acquire a cached authored graph merely to list its name.
                // A watched resource may be between its last managed reference
                // and Godot's RefCounted finalizer (Godot #83762 / #124498).
                if (ResourceLoader.Load(resource, cacheMode: ResourceLoader.CacheMode.IgnoreDeep) is not {} owner) continue;
                Walk(owner, resource, graph =>
                {
                    if (graph.ResourcePath.Length > 0)
                        found.TryAdd(graph.ResourcePath, new(graph.ResourcePath, graph.Title));
                    return false;
                });
            }
            foreach (string dir in DirAccess.GetDirectoriesAt(path))
                if (!dir.StartsWith('.')) Scan(prefix + dir);
        }
        Scan("res://");
        return found.Values.OrderBy(asset => asset.Path, StringComparer.Ordinal).ToArray();
    }

    internal static string OwnerPath(string path)
    {
        int subresource = path.IndexOf("::", StringComparison.Ordinal);
        return subresource < 0 ? path : path[..subresource];
    }

    internal static string? SceneOwner(StoryGraph graph)
    {
        string owner = OwnerPath(graph.ResourcePath);
        return owner != graph.ResourcePath && owner.GetExtension().ToLowerInvariant() is "tscn" or "scn"
            ? owner : null;
    }

    public static StoryGraph? Open(string path)
    {
        string ownerPath = OwnerPath(path);
        if (!ResourceLoader.Exists(ownerPath) || ResourceLoader.Load(ownerPath) is not {} owner) return null;
        if (ownerPath == path) return owner as StoryGraph;

        // Godot can't load an uncached subresource by path. Load its containing
        // resource normally so selection retrieves the authored object.
        StoryGraph? result = null;
        Walk(owner, ownerPath, graph =>
        {
            if (graph.ResourcePath != path) return false;
            result = graph;
            return true;
        });
        return result;
    }

    internal static void Walk(Resource owner, string path, Func<StoryGraph, bool> visitGraph)
    {
        string prefix = path + "::";
        var visited = new HashSet<Resource>();
        Visit(owner);

        bool Value(Variant value)
        {
            switch (value.VariantType)
            {
                case Variant.Type.Object when value.AsGodotObject() is Resource resource:
                    return Visit(resource);
                case Variant.Type.Array:
                    foreach (var entry in StoryNativeValues.Items(value))
                        if (Value(entry)) return true;
                    return false;
                case Variant.Type.Dictionary:
                    using (var dictionary = value.AsGodotDictionary())
                        foreach (var pair in dictionary)
                        {
                            using var key = pair.Key;
                            using var item = pair.Value;
                            if (Value(key) || Value(item)) return true;
                        }
                    return false;
                default: return false;
            }
        }

        bool Visit(Resource resource)
        {
            if (resource is Script || !visited.Add(resource)) return false;
            string resourcePath = resource.ResourcePath;
            // External assets are indexed as their own files.
            if (resourcePath.Length > 0 && resourcePath != path && !resourcePath.StartsWith(prefix, StringComparison.Ordinal))
                return false;
            if (resource is StoryGraph graph && visitGraph(graph)) return true;
            if (resource is PackedScene scene)
            {
                var state = scene.GetState();
                for (int node = 0; node < state.GetNodeCount(); node++)
                {
                    if (state.GetNodeInstance(node) is {} instance && Visit(instance)) return true;
                    for (int property = 0; property < state.GetNodePropertyCount(node); property++)
                    {
                        using var value = state.GetNodePropertyValue(node, property);
                        if (Value(value)) return true;
                    }
                }
                return false;
            }
            foreach (string name in StoryNativeValues.StoredNames(resource))
            {
                using var value = resource.Get(name);
                if (Value(value)) return true;
            }
            return false;
        }
    }

    internal static string Key(StoryGraph graph) =>
        graph.ResourcePath.Length > 0 ? graph.ResourcePath : "instance:" + graph.GetInstanceId();

    public static string Label(StoryGraphAsset asset)
    {
        if (asset.Path.Length == 0) return asset.Title + " (unsaved)";
        string path = StoryHostIntegration.Current.GraphLabel(asset.Path);
        return asset.Path.Contains("::", StringComparison.Ordinal) ? asset.Title + " — " + path : path;
    }
}
