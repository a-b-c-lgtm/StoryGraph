using Godot;
using System;
using StoryGraphKit;
namespace SignalHouseSample.Examples;
public static class DurableQuestContent
{
    public static ReferenceQuestHost Open(DurableQuestStore store,IReferenceQuestWorld world,Action<ReferenceQuestUpdate> publish){
        var graph=GD.Load<StoryGraph>("res://content/Durable/Quest.tres");
        var bindings=new StoryResourceCheckpointBindings(resource=>resource==graph?"sample.quest":throw new InvalidOperationException("Unknown quest resource."),
            identity=>identity=="sample.quest"?graph:throw new InvalidOperationException("Unknown saved resource."));
        var saved=store.Saved;
        var host=new ReferenceQuestHost(graph,bindings,store,world,saved?.Execution??Guid.NewGuid().ToString("N"),"sample.campaign",new[]{"a","b"},
            connection=>connection=="connection-a"?"a":connection=="connection-b"?"b":null,publish);
        try{
            if(saved==null)host.Start();
            else if(saved.Abandoned||saved.Interpreter.State==StoryExecution.ExecutionState.Finished)host.Runner.Restore(saved);
            else host.RestoreAndResume(saved);
            return host;
        }catch{host.Detach();throw;}
    }
}
