namespace StoryGraphKit;
// Copy authored structure while preserving canonical external fact/character assets.
public static class GraphCopy
{
    public static StoryGraph Of(StoryGraph graph){
        var copy=new StoryGraph{ResourceName=graph.ResourceName,ResourceLocalToScene=graph.ResourceLocalToScene,Title=graph.Title,Description=graph.Description,Catalog=graph.Catalog};
        foreach(var input in graph.Inputs)copy.Inputs.Add(input);
        foreach(var actor in graph.Cast)copy.Cast.Add(actor);
        foreach(var binding in graph.FactAccess)copy.FactAccess.Add(binding==null?null!:new(){ResourceName=binding.ResourceName,ResourceLocalToScene=binding.ResourceLocalToScene,Fact=binding.Fact,Access=binding.Access});
        foreach(var beat in graph.Beats){
            if(beat==null){copy.Beats.Add(null!);continue;}
            var b=new StoryBeat{ResourceName=beat.ResourceName,ResourceLocalToScene=beat.ResourceLocalToScene,Id=beat.Id,Heading=beat.Heading,Kind=beat.Kind,Character=beat.Character,Text=beat.Text,Condition=beat.Condition,Expected=beat.Expected,Predicate=Predicate(beat.Predicate),Outcome=beat.Outcome,CalledGraph=beat.CalledGraph,EditorPosition=beat.EditorPosition};
            foreach(var pair in beat.InputValues)b.InputValues.Add(new(){Input=pair.Input,Value=pair.Value.Copy()});
            foreach(var token in beat.TextTokens)b.TextTokens.Add(new(){ResourceName=token.ResourceName,ResourceLocalToScene=token.ResourceLocalToScene,Placeholder=token.Placeholder,Call=token.Call.Copy()});
            foreach(var choice in beat.Choices)b.Choices.Add(choice==null?null!:new(){ResourceName=choice.ResourceName,ResourceLocalToScene=choice.ResourceLocalToScene,Id=choice.Id,Text=choice.Text,Condition=choice.Condition,Expected=choice.Expected});
            foreach(var action in beat.Actions)b.Actions.Add(action==null?null!:new(){ResourceName=action.ResourceName,ResourceLocalToScene=action.ResourceLocalToScene,Kind=action.Kind,Fact=action.Fact,Value=action.Value,Seconds=action.Seconds,AwaitCompletion=action.AwaitCompletion,Call=action.Call?.Copy()});
            copy.Beats.Add(b);
        }
        foreach(var link in graph.Links)copy.Links.Add(link==null?null!:new(){ResourceName=link.ResourceName,ResourceLocalToScene=link.ResourceLocalToScene,From=link.From,Port=link.Port,ResponseId=link.ResponseId,To=link.To});return copy;
    }
    // Execution snapshots the entire dependency DAG once. Editor history copies
    // only this document and preserves references to independently edited graphs.
    public static StoryGraph ForExecution(StoryGraph graph){
        var copies=new System.Collections.Generic.Dictionary<StoryGraph,StoryGraph>();
        StoryGraph Copy(StoryGraph source){
            if(copies.TryGetValue(source,out var existing))return existing;
            var copy=Of(source);copies[source]=copy;
            foreach(var beat in copy.Beats)if(beat?.Kind==StoryBeat.BeatKind.CallGraph&&beat.CalledGraph!=null)beat.CalledGraph=Copy(beat.CalledGraph);
            return copy;
        }
        return Copy(graph);
    }
    static StoryPredicate? Predicate(StoryPredicate? p,System.Collections.Generic.Dictionary<StoryPredicate,StoryPredicate>? seen=null){if(p==null)return null;seen??=new();if(seen.TryGetValue(p,out var previous))return previous;var copy=new StoryPredicate{ResourceName=p.ResourceName,ResourceLocalToScene=p.ResourceLocalToScene,Kind=p.Kind,Fact=p.Fact,Expected=p.Expected,Call=p.Call?.Copy(),Compare=p.Compare,Number=p.Number,PreviewBoolean=p.PreviewBoolean,PreviewNumber=p.PreviewNumber};seen[p]=copy;foreach(var child in p.Children)copy.Children.Add(Predicate(child,seen)!);return copy;}
}
