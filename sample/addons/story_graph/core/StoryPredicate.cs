using Godot;
using System;
namespace StoryGraphKit;
[Tool,GlobalClass]
public partial class StoryPredicate : Resource
{
    public enum PredicateKind {Fact,Call,All,Any,Not,NumberCompare}
    public enum Comparison {Less,LessOrEqual,Equal,NotEqual,GreaterOrEqual,Greater}
    [Export] public PredicateKind Kind {get;set;}
    [Export] public FactDefinition? Fact {get;set;}
    [Export] public bool Expected {get;set;}=true;
    [Export] public new StoryCall? Call {get;set;}
    [Export] public Comparison Compare {get;set;}
    [Export] public double Number {get;set;}
    [Export] public bool PreviewBoolean {get;set;}
    [Export] public double PreviewNumber {get;set;}
    Godot.Collections.Array<StoryPredicate>? _children;
    // Avoid a typed self-array in generated script defaults: its element script retains this script.
    [Export] public Godot.Collections.Array<StoryPredicate> Children {get=>_children??=new();set=>_children=value;}
    public string Describe()=>Describe(new System.Collections.Generic.HashSet<StoryPredicate>());
    string Describe(System.Collections.Generic.HashSet<StoryPredicate> seen){
        if(!seen.Add(this))return "<cyclic condition>";
        string text=Kind switch{
            PredicateKind.Fact=>$"{Fact?.Title??"Missing fact"} = {Expected}",
            PredicateKind.Call=>Call?.Describe()??"Missing query",
            PredicateKind.NumberCompare=>$"{Call?.Describe()??"Missing query"} {Compare switch{Comparison.Less=>"<",Comparison.LessOrEqual=>"≤",Comparison.Equal=>"=",Comparison.NotEqual=>"≠",Comparison.GreaterOrEqual=>"≥",_=>">"}} {Number}",
            PredicateKind.Not=>"NOT ("+string.Join(", ",System.Linq.Enumerable.Select(Children,c=>c?.Describe(seen)??"Missing condition"))+")",
            _=>"("+string.Join(Kind==PredicateKind.All?" AND ":" OR ",System.Linq.Enumerable.Select(Children,c=>c?.Describe(seen)??"Missing condition"))+")"
        };seen.Remove(this);return text;
    }
    public bool Evaluate(Func<FactDefinition,bool> fact,Func<StoryCall,object?> call,bool preview=false)=>Kind switch{
        PredicateKind.Fact=>fact(Fact!)==Expected,
        PredicateKind.Call=>preview?PreviewBoolean:System.Convert.ToBoolean(call(Call!)),
        PredicateKind.All=>All(fact,call,preview),PredicateKind.Any=>Any(fact,call,preview),PredicateKind.Not=>!Children[0].Evaluate(fact,call,preview),
        PredicateKind.NumberCompare=>CompareNumber(preview?PreviewNumber:System.Convert.ToDouble(call(Call!))),_=>throw new InvalidOperationException("Unknown predicate.")
    };
    bool All(Func<FactDefinition,bool> f,Func<StoryCall,object?> c,bool preview){foreach(var child in Children)if(!child.Evaluate(f,c,preview))return false;return true;}
    bool Any(Func<FactDefinition,bool> f,Func<StoryCall,object?> c,bool preview){foreach(var child in Children)if(child.Evaluate(f,c,preview))return true;return false;}
    bool CompareNumber(double value)=>Compare switch{Comparison.Less=>value<Number,Comparison.LessOrEqual=>value<=Number,Comparison.Equal=>value==Number,Comparison.NotEqual=>value!=Number,Comparison.GreaterOrEqual=>value>=Number,Comparison.Greater=>value>Number,_=>false};
}
