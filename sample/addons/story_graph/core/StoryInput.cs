using Godot;
using System;
namespace StoryGraphKit;
/// <summary>Typed identity for one graph-local input. Drag this resource into arguments;
/// each invocation supplies a value without mutating shared resources or global facts.</summary>
[Tool,GlobalClass]
public partial class StoryInput : Resource
{
    [Export] public string Name {get;set;}="Input";
    [Export] public StoryArgument.ValueKind Kind {get;set;}
    /// <summary>For Reference inputs, a Resource class name (including consumer types).</summary>
    [Export] public string ResourceType {get;set;}="Resource";
    [Export] public StoryArgument? DefaultValue {get;set;}
    public bool Accepts(StoryArgument value){
        if(value.Input!=null)return value.Input.Kind==Kind&&(Kind!=StoryArgument.ValueKind.Reference||ResourceType=="Resource"||value.Input.ResourceType==ResourceType);
        if(value.Kind!=Kind)return false;
        if(Kind!=StoryArgument.ValueKind.Reference)return true;
        if(value.Reference==null)return false;
        for(Type? t=value.Reference.GetType();t!=null;t=t.BaseType)if(t.Name==ResourceType)return true;
        return false;
    }
}
