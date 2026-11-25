using System;
namespace StoryGraphKit;
/// <summary>Opt a public C# method into the validated story-command API.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class StoryCallableAttribute : Attribute
{
    public string Id {get;}
    public bool Query {get;}
    /// <summary>Shown in the Inspector and rehearsal without invoking the command.</summary>
    public string Help {get;set;}="";
    public string Preview {get;set;}="";
    public bool Listed {get;set;}=true;
    public StoryCallableAttribute(string id,bool query=false){Id=id;Query=query;}
}
