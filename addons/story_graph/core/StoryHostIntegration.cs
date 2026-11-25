using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
namespace StoryGraphKit;

public sealed record StoryInvocation(CutsceneDefinition Definition,Node? Source,Node? Session,string Label,bool Scheduled=false,StoryGraph? NestedGraph=null)
{
    public StoryGraph? Graph=>NestedGraph??Definition.Graph;
}
/// <summary>Game-specific authoring integration. Register once, before opening the editor or running a graph.</summary>
public class StoryHostIntegration
{
    public static StoryHostIntegration Current {get;set;}=new();
    /// <summary>Sandbox-only provider hook; implementations must never invoke gameplay effects.</summary>
    public virtual IStoryEffects CreateRehearsalEffects()=>new PreviewStoryEffects();
    public virtual IStoryCheckpointBindings CreateRehearsalBindings(StoryGraph graph)=>new StoryResourceCheckpointBindings();
    public virtual string GraphLabel(string path)=>path.TrimPrefix("res://");
    public virtual FactCatalog DefaultCatalog(){
        string path=ProjectSettings.GetSetting("story_graph/fact_catalog","").AsString();
        return path.Length>0?GD.Load<FactCatalog>(path)??throw new InvalidOperationException("Invalid story_graph/fact_catalog setting: "+path):new FactCatalog();
    }
    public virtual CutsceneDefinition? DefinitionFor(GodotObject obj)=>obj switch{CutsceneDefinition d=>d,StoryTrigger t=>t.Definition,_=>null};
    public virtual bool HandlesInspector(GodotObject obj)=>obj is CutsceneDefinition or StoryTrigger;
    public virtual string ArgumentResourceTypes(Type type)=>typeof(Resource).IsAssignableFrom(type)?type.Name:"Resource";
    public virtual bool HandlesResource(GodotObject obj)=>false;
    public virtual string EmptyHint(GodotObject obj)=>"No Story Graph is assigned.";
    public virtual Resource[] LoadSchedule()=>Array.Empty<Resource>();
    public virtual IEnumerable<StoryInvocation> Discover(Node root,IEnumerable<Resource>? schedule){
        var nodes=StorySceneValidation.Nodes(root).ToArray();var sessions=nodes.OfType<StorySession>().ToArray();
        foreach(var trigger in nodes.OfType<StoryTrigger>())if(trigger.Definition?.Graph!=null)
            yield return new(trigger.Definition,trigger,trigger.Session??(sessions.Length==1?sessions[0]:null),root.GetPathTo(trigger).ToString());

    }
        // Scene foundations are reusable hosts; no game authoring plugin is required.
    public virtual List<string> ValidateScene(StoryGraph graph,Node scope,Node? session,IEnumerable<GodotObject>? providers=null){
        var errors=new List<string>();
        if(session!=null&&(session!=scope&&!scope.IsAncestorOf(session))){errors.Add("Story session belongs to another scene.");return errors;}
        if(session is StorySession host)errors.AddRange(host.ValidateBindings(graph,scope));
        else errors.Add("Assign a StorySession for scene binding validation.");
        return errors;
    }
#if TOOLS
    public virtual void AssignGraph(GodotObject owner,StoryGraph graph,string outcome,EditorUndoRedoManager history){
        var definition=DefinitionFor(owner);
        if(definition!=null){
            history.CreateAction("Assign story graph",customContext:definition);
            history.AddDoProperty(definition,nameof(CutsceneDefinition.Graph),graph);history.AddUndoProperty(definition,nameof(CutsceneDefinition.Graph),Variant.From(definition.Graph));
            if(definition.Outcomes.Length==0){history.AddDoProperty(definition,nameof(CutsceneDefinition.Outcomes),new[]{outcome});history.AddUndoProperty(definition,nameof(CutsceneDefinition.Outcomes),definition.Outcomes);}
            history.CommitAction();EditorInterface.Singleton.SetObjectEdited(definition,true);
        }else if(owner is StoryTrigger trigger){
            var added=new CutsceneDefinition{Id=Guid.NewGuid().ToString("N"),Graph=graph,Outcomes=new[]{outcome}};
            history.CreateAction("Assign new story",customContext:trigger);history.AddDoProperty(trigger,nameof(StoryTrigger.Definition),added);history.AddUndoProperty(trigger,nameof(StoryTrigger.Definition),Variant.From(trigger.Definition));history.CommitAction();
        }else throw new InvalidOperationException("The host must implement graph assignment for "+owner.GetType().Name);
    }
#endif
}
