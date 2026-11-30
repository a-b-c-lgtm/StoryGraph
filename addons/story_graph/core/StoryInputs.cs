using System;
using System.Collections.Generic;
using System.Linq;
namespace StoryGraphKit;
public static class StoryInputs
{
    public static List<string> Errors(StoryGraph target,IEnumerable<StoryInputValue> supplied,StoryGraph? caller=null) =>
        Errors(target, supplied, caller, internPaths: false);

    internal static bool Contains(StoryGraph graph, StoryInput input, bool internPaths) =>
        internPaths ? graph.Inputs.Any(declared => GraphValidator.Same(declared, input, true)) : graph.Inputs.Contains(input);

    internal static List<string> Errors(StoryGraph target,IEnumerable<StoryInputValue> supplied,StoryGraph? caller,bool internPaths){
        var errors=new List<string>();var seen=new HashSet<object>();
        foreach(var pair in supplied){
            if(pair?.Input==null||!Contains(target,pair.Input,internPaths)){errors.Add("Input argument is not declared by the called graph.");continue;}
            if(!seen.Add(GraphValidator.Identity(pair.Input,internPaths)))errors.Add("Duplicate graph input: "+pair.Input.Name);
            if(pair.Value==null||!pair.Input.Accepts(pair.Value))errors.Add("Graph input has an incompatible value: "+pair.Input.Name);
            if(pair.Value?.Input is {} source&&(caller==null||!Contains(caller,source,internPaths)))errors.Add("Input source is not declared by the caller.");
        }
        foreach(var input in target.Inputs)if(!seen.Contains(GraphValidator.Identity(input,internPaths))&&input.DefaultValue==null)errors.Add("Missing required graph input: "+input.Name);
        return errors;
    }
    internal static Dictionary<StoryInput,StoryArgument> Bind(StoryGraph graph,IEnumerable<StoryInputValue> supplied,Func<StoryArgument,StoryArgument> resolve){
        var result=new Dictionary<StoryInput,StoryArgument>();
        foreach(var input in graph.Inputs)if(input.DefaultValue!=null)result[input]=resolve(input.DefaultValue);
        foreach(var pair in supplied)result[pair.Input]=resolve(pair.Value);
        return result;
    }
}
