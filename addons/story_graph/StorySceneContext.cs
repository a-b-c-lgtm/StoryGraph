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
internal sealed record StoryGraphAsset(string Path,StoryGraph Graph,Resource? Owner=null);
internal static class StoryGraphAssets
{
    const string GraphScript="res://addons/story_graph/core/StoryGraph.cs";
    public static StoryGraphAsset[] Find(){
        var found=new Dictionary<string,StoryGraphAsset>(StringComparer.Ordinal);
        var scripts=new Dictionary<string,bool>(StringComparer.Ordinal);
        bool GraphType(string path){
            if(scripts.TryGetValue(path,out bool result))return result;
            result=false;
            if(path==GraphScript)result=true;
            else if(ResourceLoader.Load(path) is Script script){
                var seen=new HashSet<ulong>();
                for(Script? current=script;current!=null&&seen.Add(current.GetInstanceId());current=current.GetBaseScript())
                    if(current.ResourcePath==GraphScript){result=true;break;}
            }
            scripts[path]=result;return result;
        }
        string DependencyPath(string dependency){
            int index=dependency.LastIndexOf("res://",StringComparison.Ordinal);
            if(index>=0)return dependency[index..];
            string identity=dependency.Split("::")[0];
            if(identity.StartsWith("uid://",StringComparison.Ordinal)){
                long id=ResourceUid.TextToId(identity);if(ResourceUid.HasId(id))return ResourceUid.GetIdPath(id);
            }
            return identity;
        }
        bool Candidate(string path)=>ResourceLoader.GetDependencies(path).Select(DependencyPath)
            .Any(dependency=>dependency.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)||dependency.EndsWith(".gd",StringComparison.OrdinalIgnoreCase)?GraphType(dependency):false);
        void LoadGraphs(string path){
            // Load resource data only; never instantiate a scene or execute its _Ready.
            var owner=ResourceLoader.Load(path);if(owner==null)return;
            var seen=new HashSet<ulong>();
            void Value(Variant value){
                if(value.VariantType==Variant.Type.Object&&value.AsGodotObject() is Resource resource)Visit(resource);
                else if(value.VariantType==Variant.Type.Array)foreach(var item in value.AsGodotArray())Value(item);
                else if(value.VariantType==Variant.Type.Dictionary)foreach(var item in value.AsGodotDictionary()){Value(item.Key);Value(item.Value);}
            }
            void Visit(Resource resource){
                if(!seen.Add(resource.GetInstanceId())||resource is Script)return;
                if(resource is StoryGraph graph){var asset=new StoryGraphAsset(graph.ResourcePath,graph,owner);found.TryAdd(Key(graph),asset);}
                if(resource is PackedScene scene){
                    var state=scene.GetState();
                    for(int node=0;node<state.GetNodeCount();node++){
                        if(state.GetNodeInstance(node) is {} instance)Visit(instance);
                        for(int property=0;property<state.GetNodePropertyCount(node);property++)Value(state.GetNodePropertyValue(node,property));
                    }
                    return;
                }
                foreach(var property in resource.GetPropertyList()){
                    string name=property["name"].AsString();
                    if(name!="script"&&(property["usage"].AsInt64()&(long)PropertyUsageFlags.Storage)!=0)Value(resource.Get(name));
                }
            }
            Visit(owner);
        }
        void Scan(string path){
            if(path!="res://"&&FileAccess.FileExists(path+"/.gdignore"))return;
            string prefix=path.EndsWith('/')?path:path+"/";
            foreach(string file in DirAccess.GetFilesAt(path)){
                string extension=file.GetExtension().ToLowerInvariant();
                if(extension is not ("tres" or "res" or "tscn" or "scn"))continue;
                string resource=prefix+file;if(Candidate(resource))LoadGraphs(resource);
            }
            foreach(string dir in DirAccess.GetDirectoriesAt(path))if(!dir.StartsWith('.'))Scan(prefix+dir);
        }
        Scan("res://");return found.Values.OrderBy(asset=>asset.Path,StringComparer.Ordinal).ToArray();
    }
    internal static string Key(StoryGraph graph)=>graph.ResourcePath.Length>0?graph.ResourcePath:"instance:"+graph.GetInstanceId();
    public static string Label(StoryGraphAsset asset){
        string path=StoryHostIntegration.Current.GraphLabel(asset.Path);
        return asset.Path.Contains("::",StringComparison.Ordinal)?asset.Graph.Title+" — "+path:asset.Path.Length==0?asset.Graph.Title+" (unsaved)":path;
    }
}
