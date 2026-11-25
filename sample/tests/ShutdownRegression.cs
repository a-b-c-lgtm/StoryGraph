using Godot;
using System;
namespace StoryGraphSdkTests;
/// <summary>Load alone reproduced the old typed self-array script-default retention.</summary>
public partial class ShutdownRegression : Node
{
    public override void _Ready(){
        using var script=GD.Load<Script>("res://addons/story_graph/core/StoryPredicate.cs");
        if(script==null)throw new InvalidOperationException("Predicate script did not load.");
        using var predicate=new StoryGraphKit.StoryPredicate();
        if(predicate.Children.Count!=0)throw new InvalidOperationException("New predicates require empty child arrays.");
        GD.Print("PASS · Predicate script loads and initializes typed children");
        Callable.From(()=>GetTree().Quit()).CallDeferred();
    }
}
