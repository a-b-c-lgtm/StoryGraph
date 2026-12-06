using System.Collections.Generic;

namespace StoryGraphKit;
// Copy authored structure while preserving canonical external fact/character assets.
public static class GraphCopy
{
    public static StoryGraph Of(StoryGraph graph)
    {
        var copy = Header(graph);
        foreach (var _ in CopyMembers(graph, copy)) { }
        return copy;
    }

    static StoryGraph Header(StoryGraph graph) => new()
    {
        ResourceName = graph.ResourceName, ResourceLocalToScene = graph.ResourceLocalToScene,
        Title = graph.Title, Description = graph.Description, Catalog = graph.Catalog,
    };

    static IEnumerable<int> CopyMembers(StoryGraph graph, StoryGraph copy)
    {
        foreach (var input in graph.Inputs) { copy.Inputs.Add(input); yield return 0; }
        foreach (var actor in graph.Cast) { copy.Cast.Add(actor); yield return 0; }
        foreach (var binding in graph.FactAccess)
        {
            copy.FactAccess.Add(binding == null ? null! : new() { ResourceName = binding.ResourceName,
                ResourceLocalToScene = binding.ResourceLocalToScene, Fact = binding.Fact, Access = binding.Access });
            yield return 0;
        }
        foreach (var beat in graph.Beats) { copy.Beats.Add(beat == null ? null! : Beat(beat)); yield return 0; }
        foreach (var link in graph.Links)
        {
            copy.Links.Add(link == null ? null! : new() { ResourceName = link.ResourceName,
                ResourceLocalToScene = link.ResourceLocalToScene, From = link.From, Port = link.Port,
                ResponseId = link.ResponseId, To = link.To });
            yield return 0;
        }
    }

    internal static StoryBeat Beat(StoryBeat beat)
    {
        var copy=new StoryBeat{ResourceName=beat.ResourceName,ResourceLocalToScene=beat.ResourceLocalToScene,Id=beat.Id,Heading=beat.Heading,Kind=beat.Kind,Character=beat.Character,Text=beat.Text,Condition=beat.Condition,Expected=beat.Expected,Predicate=Predicate(beat.Predicate),Outcome=beat.Outcome,CalledGraph=beat.CalledGraph,EditorPosition=beat.EditorPosition};
        foreach(var pair in beat.InputValues)copy.InputValues.Add(new(){Input=pair.Input,Value=pair.Value.Copy()});
        // Native Inspector array growth and new token resources are incomplete authoring states.
        foreach(var token in beat.TextTokens)copy.TextTokens.Add(token==null?null!:new(){ResourceName=token.ResourceName,ResourceLocalToScene=token.ResourceLocalToScene,Placeholder=token.Placeholder,Call=token.Call?.Copy()!});
        foreach(var choice in beat.Choices)copy.Choices.Add(choice==null?null!:new(){ResourceName=choice.ResourceName,ResourceLocalToScene=choice.ResourceLocalToScene,Id=choice.Id,Text=choice.Text,Condition=choice.Condition,Expected=choice.Expected});
        foreach(var action in beat.Actions)copy.Actions.Add(action==null?null!:Action(action));
        return copy;
    }

    internal static StoryAction Action(StoryAction action) =>
        new(){ResourceName=action.ResourceName,ResourceLocalToScene=action.ResourceLocalToScene,Kind=action.Kind,Fact=action.Fact,Value=action.Value,Seconds=action.Seconds,AwaitCompletion=action.AwaitCompletion,Call=action.Call?.Copy()};

    // Execution snapshots the entire dependency DAG. Editor history only copies
    // one document, preserving references to independently edited graphs.
    public static StoryGraph ForExecution(StoryGraph graph) => ForExecution(graph, isolateInputs: false);

    internal static StoryGraph ForExecution(StoryGraph graph, bool isolateInputs) =>
        ForExecution(graph, isolateInputs ? new InputCopies() : null);

    static StoryGraph ForExecution(StoryGraph graph, InputCopies? inputs)
    {
        var copies = new Dictionary<StoryGraph, StoryGraph>();
        foreach (var _ in CopyClosure(StoryGraphCalls.Graphs(graph), copies, inputs)) { }
        return copies[graph];
    }

    internal static IEnumerable<int> PrepareClosure(IEnumerable<StoryGraph> graphs,
        Dictionary<StoryGraph, StoryGraph> copies) => CopyClosure(graphs, copies, new InputCopies());

    static IEnumerable<int> CopyClosure(IEnumerable<StoryGraph> graphs,
        Dictionary<StoryGraph, StoryGraph> copies, InputCopies? inputs)
    {
        foreach (var source in graphs)
        {
            var copy = Header(source);
            copies.Add(source, copy);
            foreach (var step in CopyMembers(source, copy)) yield return step;
        }

        foreach (var copy in copies.Values)
        {
            if (inputs != null)
            {
                copy.Catalog = inputs.Catalog(copy.Catalog);
                for (int i = 0; i < copy.Inputs.Count; i++)
                {
                    copy.Inputs[i] = inputs.Copy(copy.Inputs[i]);
                    yield return 0;
                }
            }
            foreach (var beat in copy.Beats)
            {
                if (beat?.Kind == StoryBeat.BeatKind.CallGraph && beat.CalledGraph != null)
                    beat.CalledGraph = copies[beat.CalledGraph];
                if (beat != null && inputs != null) inputs.Remap(beat);
                yield return 0;
            }
        }
    }

    internal static StoryBeat InspectBeat(StoryBeat beat)
    {
        var copy = Beat(beat);
        var inputs = new InputCopies();
        if (copy.Kind == StoryBeat.BeatKind.CallGraph && copy.CalledGraph is {} child)
            copy.CalledGraph = ForExecution(child, inputs);
        inputs.Remap(copy);
        return copy;
    }

    sealed class InputCopies
    {
        readonly Dictionary<StoryInput, StoryInput> _copies = new();
        readonly Dictionary<FactCatalog, FactCatalog> _catalogs = new();

        internal FactCatalog Catalog(FactCatalog source)
        {
            if (_catalogs.TryGetValue(source, out var copy)) return copy;
            copy = new FactCatalog { ResourceName = source.ResourceName, ResourceLocalToScene = source.ResourceLocalToScene,
                Facts = new(source.Facts) };
            _catalogs.Add(source, copy);
            return copy;
        }

        internal StoryInput Copy(StoryInput source)
        {
            if (_copies.TryGetValue(source, out var copy)) return copy;
            copy = new StoryInput { ResourceName = source.ResourceName, ResourceLocalToScene = source.ResourceLocalToScene,
                Name = source.Name, Kind = source.Kind, ResourceType = source.ResourceType };
            _copies.Add(source, copy);
            if (source.DefaultValue is {} value)
            {
                copy.DefaultValue = value.Copy();
                RemapArgument(copy.DefaultValue);
            }
            return copy;
        }

        internal void Remap(StoryBeat beat)
        {
            if (beat.Kind != StoryBeat.BeatKind.CallGraph) beat.CalledGraph = null;
            foreach (var pair in beat.InputValues)
            {
                if (pair.Input != null) pair.Input = Copy(pair.Input);
                RemapArgument(pair.Value);
            }
            foreach (var token in beat.TextTokens) RemapCall(token?.Call);
            foreach (var action in beat.Actions) if (action != null) RemapCall(action.Call);
            if (beat.Predicate == null) return;
            var visited = new HashSet<StoryPredicate>();
            void Visit(StoryPredicate node)
            {
                if (!visited.Add(node)) return;
                RemapCall(node.Call);
                foreach (var child in node.Children) if (child != null) Visit(child);
            }
            Visit(beat.Predicate);
        }

        void RemapArgument(StoryArgument argument)
        {
            if (argument.Input is {} input) argument.Input = Copy(input);
        }

        void RemapCall(StoryCall? call)
        {
            if (call == null) return;
            foreach (var argument in call.Arguments) if (argument != null) RemapArgument(argument);
        }
    }

    static StoryPredicate? Predicate(StoryPredicate? p,Dictionary<StoryPredicate,StoryPredicate>? seen=null){if(p==null)return null;seen??=new();if(seen.TryGetValue(p,out var previous))return previous;var copy=new StoryPredicate{ResourceName=p.ResourceName,ResourceLocalToScene=p.ResourceLocalToScene,Kind=p.Kind,Fact=p.Fact,Expected=p.Expected,Call=p.Call?.Copy(),Compare=p.Compare,Number=p.Number,PreviewBoolean=p.PreviewBoolean,PreviewNumber=p.PreviewNumber};seen[p]=copy;foreach(var child in p.Children)copy.Children.Add(Predicate(child,seen)!);return copy;}
}
