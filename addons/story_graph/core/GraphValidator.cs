using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
namespace StoryGraphKit;
public static class GraphValidator
{
    public static List<string> Warnings(StoryGraph graph)=>StoryGraphCalls.Graphs(graph).SelectMany(g=>g.Cast).Where(c=>c!=null&&c.Portrait==null).Distinct().Select(c=>"Assign a default portrait for "+c.DisplayName+" ("+c.Id+").").ToList();
    public static List<string> Errors(StoryGraph graph) => Errors(graph, internPaths: false);

    // IgnoreDeep gives export validation saved dependencies, and may load the same path
    // as multiple objects. Packaged resources loaded normally share the canonical instance.
    internal static object Identity(Resource resource, bool internPaths) =>
        internPaths && resource.ResourcePath is { Length: > 0 } path ? path : resource;

    internal static bool Same(Resource? left, Resource? right, bool internPaths) =>
        left == right || internPaths && left != null && right != null &&
        left.ResourcePath is { Length: > 0 } path && path == right.ResourcePath;

    internal static List<string> Errors(StoryGraph graph, bool internPaths)
    {
        using var timing = Diagnostics.StoryProfiler.Measure("structural validation", graph);
        var errors=new List<string>();var active=new HashSet<object>();var checkedGraphs=new HashSet<object>();var deepest=new Dictionary<object,int>();
        void Visit(StoryGraph current,int depth,string path){
            object identity = Identity(current, internPaths);
            if(active.Contains(identity)){errors.Add(path+": recursive graph calls are not supported.");return;}
            if(depth>StoryGraphCalls.MaxDepth){errors.Add(path+": graph call depth exceeds "+StoryGraphCalls.MaxDepth+".");return;}
            if(deepest.TryGetValue(identity,out int previous)&&previous>=depth)return;
            deepest[identity]=depth;active.Add(identity);
            if(checkedGraphs.Add(identity))foreach(var error in LocalErrors(current, internPaths))errors.Add(path+": "+error);
            foreach(var call in current.Beats.Where(b=>b?.Kind==StoryBeat.BeatKind.CallGraph)){
                if(call.CalledGraph==null){errors.Add(path+" / "+call.Heading+": assign a Called Graph resource.");continue;}
                if(!Same(call.CalledGraph.Catalog,graph.Catalog,internPaths))errors.Add(path+" / "+call.Heading+": called graphs must use the same canonical fact catalog.");
                if(!call.CalledGraph.Beats.Any(b=>b?.Kind==StoryBeat.BeatKind.Finish))errors.Add(path+" / "+call.Heading+": called graph needs a Finish outcome to return.");
                foreach(var error in StoryInputs.Errors(call.CalledGraph,call.InputValues,current,internPaths))errors.Add(path+" / "+call.Heading+": "+error);
                Visit(call.CalledGraph,depth+1,path+" / "+call.Heading+" → "+call.CalledGraph.Title);
            }
            active.Remove(identity);
        }
        Visit(graph,0,graph.Title);return errors;
    }
    static List<string> LocalErrors(StoryGraph graph,bool internPaths){
        var errors=new List<string>();
        var inputNames=new HashSet<string>();
        foreach(var input in graph.Inputs){
            if(input==null||string.IsNullOrWhiteSpace(input.Name)||!inputNames.Add(input.Name)){errors.Add("Graph inputs need unique, nonempty names.");continue;}
            if(input.DefaultValue!=null&&(input.DefaultValue.Input!=null||!input.Accepts(input.DefaultValue)))errors.Add("Invalid graph input default: "+input.Name);
        }
        var facts=new Dictionary<string,FactDefinition>();var access=new Dictionary<string,FactBinding.Permission>();
        if(graph.Catalog==null)errors.Add("Assign a fact catalog.");
        else foreach(var fact in graph.Catalog.Facts){if(fact==null||string.IsNullOrWhiteSpace(fact.Id)||!facts.TryAdd(fact.Id,fact))errors.Add("Fact catalog has a missing definition, empty ID, or duplicate ID.");}
        foreach(var binding in graph.FactAccess){
            if(binding?.Fact==null||!facts.TryGetValue(binding.Fact.Id,out var defined)||!Same(defined,binding.Fact,internPaths)){errors.Add("Fact access references a definition outside the catalog.");continue;}
            if(!access.TryAdd(binding.Fact.Id,binding.Access))errors.Add("Duplicate permission: "+binding.Fact.Title);
        }
        void Fact(FactDefinition? fact,bool write,string source){
            if(fact==null||!facts.TryGetValue(fact.Id,out var defined)||!Same(defined,fact,internPaths)){errors.Add(source+": unregistered/missing fact.");return;}
            if(!access.TryGetValue(fact.Id,out var permission)||write&&permission!=FactBinding.Permission.ReadWrite)errors.Add(source+": no "+(write?"write":"read")+" permission for "+fact.Title);
        }
        var characters=new Dictionary<string,CharacterDefinition>();
        foreach(var character in graph.Cast)if(character==null||string.IsNullOrWhiteSpace(character.Id)||!characters.TryAdd(character.Id,character))errors.Add("Cast has an empty or duplicate character identity.");
        void Character(CharacterDefinition? character,string source){if(character==null||!characters.TryGetValue(character.Id,out var defined)||!Same(defined,character,internPaths))errors.Add(source+": character must reference a declared cast member.");}
        void Call(StoryCall? call,string source,bool query=false){foreach(var error in StoryCommandRegistry.Errors(call))errors.Add(source+": "+error);if(call!=null&&StoryCommandRegistry.Commands.TryGetValue(call.CommandId,out var signature)&&query&&!signature.Query)errors.Add(source+": condition/text commands must be read-only queries.");if(call!=null)foreach(var argument in call.Arguments){if(argument.Input!=null&&!StoryInputs.Contains(graph,argument.Input,internPaths))errors.Add(source+": undeclared graph input.");if(argument.Input!=null)continue;if(argument.Reference is CharacterDefinition actor)Character(actor,source);if(argument.Reference is FactDefinition fact)Fact(fact,false,source);}}
        var visiting=new HashSet<StoryPredicate>();
        void Predicate(StoryPredicate? predicate,string source){if(predicate==null||!visiting.Add(predicate)){errors.Add(source+": missing or cyclic predicate.");return;}if(predicate.Kind==StoryPredicate.PredicateKind.Fact)Fact(predicate.Fact,false,source);else if(predicate.Kind is StoryPredicate.PredicateKind.Call or StoryPredicate.PredicateKind.NumberCompare){Call(predicate.Call,source,true);if(predicate.Call!=null&&StoryCommandRegistry.Commands.TryGetValue(predicate.Call.CommandId,out var signature)){var type=signature.Method.ReturnType;if(predicate.Kind==StoryPredicate.PredicateKind.Call&&type!=typeof(bool))errors.Add(source+": a boolean condition requires a bool query.");if(predicate.Kind==StoryPredicate.PredicateKind.NumberCompare&&(type!=typeof(int)&&type!=typeof(float)&&type!=typeof(double)))errors.Add(source+": a numeric comparison requires a numeric query.");}if(!double.IsFinite(predicate.Number))errors.Add(source+": numeric comparison must be finite.");}else {if(predicate.Children.Count==0||predicate.Kind==StoryPredicate.PredicateKind.Not&&predicate.Children.Count!=1)errors.Add(source+": predicate needs valid child conditions.");foreach(var child in predicate.Children)Predicate(child,source);}visiting.Remove(predicate);}
        var beats=new Dictionary<string,StoryBeat>();
        foreach(var beat in graph.Beats){
            if(beat==null||string.IsNullOrWhiteSpace(beat.Id)||!beats.TryAdd(beat.Id,beat)){errors.Add("Graph has missing beats or duplicate IDs.");continue;}
            string source=beat.Heading;
            if(beat.Kind==StoryBeat.BeatKind.Dialogue){Character(beat.Character,source);if(string.IsNullOrWhiteSpace(beat.Text))errors.Add(source+": dialogue is empty.");}
            if(beat.Kind==StoryBeat.BeatKind.Choice){if(beat.Choices.Count==0)errors.Add(source+": add a response.");var ids=new HashSet<string>();foreach(var choice in beat.Choices){if(choice==null){errors.Add(source+": missing response.");continue;}if(string.IsNullOrWhiteSpace(choice.Id)||!ids.Add(choice.Id))errors.Add(source+": duplicate/empty response identity.");if(choice.Condition!=null)Fact(choice.Condition,false,source);}}
            if(beat.Kind==StoryBeat.BeatKind.Condition){if(beat.Predicate!=null)Predicate(beat.Predicate,source);else Fact(beat.Condition,false,source);}
            foreach(var token in beat.TextTokens)if(token==null||string.IsNullOrEmpty(token.Placeholder))errors.Add(source+": a text token needs its placeholder and query.");else Call(token.Call,source,true);
            if(beat.Kind==StoryBeat.BeatKind.Finish&&string.IsNullOrWhiteSpace(beat.Outcome))errors.Add(source+": supply a finish outcome.");
            if(beat.Kind==StoryBeat.BeatKind.Actions)foreach(var action in beat.Actions){
                if(action==null){errors.Add(source+": missing action.");continue;}
                if(action.Kind==StoryAction.ActionKind.SetFact)Fact(action.Fact,true,source);
                if(action.Kind==StoryAction.ActionKind.CallCommand)Call(action.Call,source);
                if(!Enum.IsDefined(action.Kind))errors.Add(source+": unknown action kind.");
                if(!double.IsFinite(action.Seconds)||action.Seconds<0)errors.Add(source+": duration must be finite and non-negative.");
            }
        }
        if(graph.Beats.Count(b=>b?.Kind==StoryBeat.BeatKind.Entry)!=1)errors.Add("Graph needs exactly one Entry beat.");
        var outputs=new HashSet<(string,int)>();
        foreach(var link in graph.Links){
            if(link==null||!beats.TryGetValue(link.From,out var from)||!beats.TryGetValue(link.To,out var to)){errors.Add("Connection references a missing beat.");continue;}
            int port=StoryGraph.OutputPort(link,from);
            if(to.Kind==StoryBeat.BeatKind.Entry||port<0||port>=from.OutputCount||!outputs.Add((link.From,port)))errors.Add(from.Heading+": invalid or duplicate output connection.");
        }
        foreach(var beat in beats.Values)for(int port=0;port<beat.OutputCount;port++)if(!outputs.Contains((beat.Id,port)))errors.Add(beat.Heading+": connect output "+(port+1)+".");
        return errors;
    }
}
