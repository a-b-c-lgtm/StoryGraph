using Godot;
using System;
using System.Collections.Generic;
namespace StoryGraphKit;
/// <summary>A reusable, read-only condition for triggers, interaction gates and visibility.
/// Uses the same predicate language as graph branches. Catalog and Reads explicitly declare
/// which canonical facts this condition may inspect; query providers supply game-specific rules.</summary>
[Tool,GlobalClass]
public partial class StoryCondition : Resource
{
    [Export] public FactCatalog Catalog {get;set;}=null!;
    [Export] public Godot.Collections.Array<FactDefinition> Reads {get;set;}=new();
    [Export] public StoryPredicate Predicate {get;set;}=null!;
    public List<string> Errors(){
        var errors=new List<string>();var seen=new HashSet<StoryPredicate>();var facts=new HashSet<FactDefinition>();
        if(Catalog==null)errors.Add("Assign a canonical fact catalog.");
        else errors.AddRange(Catalog.Errors());
        foreach(var fact in Reads){if(fact==null||Catalog==null||!Catalog.Facts.Contains(fact))errors.Add("Condition reads a fact outside its catalog.");else if(!facts.Add(fact))errors.Add("Duplicate condition read permission: "+fact.Title);}
        void Visit(StoryPredicate? p){
            if(p==null||!seen.Add(p)){errors.Add("Missing or cyclic condition predicate.");return;}
            if(p.Kind==StoryPredicate.PredicateKind.Fact){if(p.Fact==null||!facts.Contains(p.Fact))errors.Add("Condition has no read permission for: "+(p.Fact?.Title??"<missing fact>"));}
            else if(p.Kind is StoryPredicate.PredicateKind.Call or StoryPredicate.PredicateKind.NumberCompare){
                errors.AddRange(StoryCommandRegistry.Errors(p.Call));
                if(p.Call!=null&&StoryCommandRegistry.Commands.TryGetValue(p.Call.CommandId,out var signature)){
                    var type=signature.Method.ReturnType;
                    if(!signature.Query)errors.Add("Conditions may only invoke read-only queries.");
                    if(p.Kind==StoryPredicate.PredicateKind.Call&&type!=typeof(bool))errors.Add("A boolean condition requires a bool query.");
                    if(p.Kind==StoryPredicate.PredicateKind.NumberCompare&&type!=typeof(int)&&type!=typeof(float)&&type!=typeof(double))errors.Add("A numeric condition requires a numeric query.");
                    foreach(var a in p.Call.Arguments)if(a.Reference is FactDefinition f&&!facts.Contains(f))errors.Add("Query has no read permission for: "+f.Title);
                }
                if(!double.IsFinite(p.Number))errors.Add("Numeric comparison must be finite.");
            }else if(p.Kind is StoryPredicate.PredicateKind.All or StoryPredicate.PredicateKind.Any or StoryPredicate.PredicateKind.Not){
                if(p.Children.Count==0||p.Kind==StoryPredicate.PredicateKind.Not&&p.Children.Count!=1)errors.Add("Condition needs valid child predicates.");
                foreach(var child in p.Children)Visit(child);
            }else errors.Add("Unknown predicate kind.");
            seen.Remove(p);
        }
        Visit(Predicate);return errors;
    }
    // Validation is deliberately not cached: Resources are editable, including during editor play.
    // Call Compile once when a consumer binds a long-lived observer or eligibility rule.
    public Func<bool> Compile(Func<FactDefinition,bool> read,Func<StoryCall,object?>? query=null){
        var errors=Errors();if(errors.Count>0)throw new InvalidOperationException(string.Join("\n",errors));
        return ()=>Predicate.Evaluate(read,query??(_=>throw new InvalidOperationException("This condition requires a query provider.")));
    }
    public bool Evaluate(Func<FactDefinition,bool> read,Func<StoryCall,object?>? query=null)=>Compile(read,query)();
}
