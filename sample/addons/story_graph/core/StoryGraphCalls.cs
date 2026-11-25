using System.Collections.Generic;
using System.Linq;
namespace StoryGraphKit;

public static class StoryGraphCalls
{
    public const int MaxDepth=32;
    // Cycle-safe for editor discovery, including temporarily invalid documents.
    public static IEnumerable<StoryGraph> Graphs(StoryGraph root){
        var seen=new HashSet<StoryGraph>();var pending=new Stack<StoryGraph>();pending.Push(root);
        while(pending.TryPop(out var graph)){
            if(!seen.Add(graph))continue;yield return graph;
            foreach(var beat in graph.Beats)if(beat?.Kind==StoryBeat.BeatKind.CallGraph&&beat.CalledGraph!=null)pending.Push(beat.CalledGraph);
        }
    }
    public static IEnumerable<FactBinding> Facts(StoryGraph root)=>Graphs(root).SelectMany(g=>g.FactAccess).Where(b=>b?.Fact!=null).GroupBy(b=>b.Fact).Select(g=>g.OrderByDescending(b=>b.Access==FactBinding.Permission.ReadWrite).First());
}
