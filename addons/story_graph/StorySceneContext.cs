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
internal static class StoryGraphAssets
{
    public static string[] Find(){
        var found=new List<string>();
        void Scan(string path){
            if(path!="res://"&&FileAccess.FileExists(path+"/.gdignore"))return;
            string prefix=path.EndsWith('/')?path:path+"/";
            foreach(string file in DirAccess.GetFilesAt(path))if(file.EndsWith(".tres")){
                using var input=FileAccess.Open(prefix+file,FileAccess.ModeFlags.Read);
                if(input?.GetLine().Contains("script_class=\"StoryGraph\"")==true)found.Add(prefix+file);
            }
            foreach(string dir in DirAccess.GetDirectoriesAt(path))if(!dir.StartsWith('.'))Scan(prefix+dir);
        }
        Scan("res://");return found.OrderBy(p=>p,StringComparer.Ordinal).ToArray();
    }
    public static string Label(string path)=>StoryHostIntegration.Current.GraphLabel(path);
}
