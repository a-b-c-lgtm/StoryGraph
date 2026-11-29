using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
namespace StoryGraphKit;
public partial class StoryRunner
{
    public bool AttachChoices {get;set;}=true;
    public StorySession? GraphSession {get;set;}
    public StoryExecution? GraphExecution=>DurableExecution?.Execution;
    public StoryDurableRunner? DurableExecution {get;private set;}
    StoryDurableInfo _durableInfo;StoryPresentationRequest? _durableRequest;
    StorySessionDurableHost? _durableHost;StoryLine? _lastDialogue;string _lastTimer="";
    void DurableStateChanged(StoryDurableChange change){
        _durableInfo=change.Info;
        _durableRequest=!change.Info.IsTerminal&&!change.Info.PresentationCompleted&&change.Info.State is StoryExecution.ExecutionState.Dialogue or StoryExecution.ExecutionState.Choice?DurableExecution!.Presentation:null;
        GraphSession!.NotifyDurableChanged(change);
    }
    async Task StartGraph(List<GodotObject> context,bool staged=false){
        try{
            if(DurableExecution!=null){DurableExecution.DurableChanged-=DurableStateChanged;DurableExecution.NotificationFailed-=GraphSession!.NotifyDurableNotificationFailed;}
            _durableRequest=null;_lastTimer="";_lastDialogue=null;if(GraphSession==null)throw new InvalidOperationException("Assign a StorySession.");
            var resources=new Dictionary<Resource,string>();
            void Register(Resource resource){if(resources.ContainsKey(resource))return;resources.Add(resource,resource.ResourcePath.Length>0?resource.ResourcePath:Definition!.Id+"/binding/"+resources.Count);}
            foreach(var graph in StoryGraphCalls.Graphs(Definition!.Graph!)){Register(graph);foreach(var beat in graph.Beats){foreach(var action in beat.Actions)if(action.Call!=null)foreach(var argument in action.Call.Arguments)if(argument.Reference!=null)Register(argument.Reference);foreach(var pair in beat.InputValues)if(pair.Value.Reference!=null)Register(pair.Value.Reference);}foreach(var input in graph.Inputs)if(input.DefaultValue?.Reference!=null)Register(input.DefaultValue.Reference);}
            foreach(var pair in Definition.InputValues)if(pair.Value.Reference!=null)Register(pair.Value.Reference);
            var bindings=new StoryResourceCheckpointBindings(r=>resources.TryGetValue(r,out var id)?id:throw new InvalidOperationException("Unbound durable resource."),id=>resources.FirstOrDefault(p=>p.Value==id).Key??throw new InvalidOperationException("Unresolved durable resource: "+id));var saved=_adapter.LoadCheckpoint(Definition!);
            _durableHost=new(GraphSession,context.Where(GodotObject.IsInstanceValid).Distinct().ToArray(),bindings);
            DurableExecution=new(Definition!.Graph!,bindings,new StoryAdapterDurableStore(_adapter,Definition,saved?.Revision??0),_durableHost,saved?.Execution??Guid.NewGuid().ToString("N"),saved?.Scope??Definition.Id,inputs:Definition.InputValues){AttachChoices=AttachChoices};
            DurableExecution.DurableChanged+=DurableStateChanged;
            DurableExecution.NotificationFailed+=GraphSession.NotifyDurableNotificationFailed;
            if(staged){await PreparationFrame();if(!Active||_leaving)return;}
            if(saved!=null){DurableExecution.Restore(saved);DurableExecution.Resume();}else DurableExecution.Start();
            await DriveGraph();
        }catch(Exception error){if(Active&&!_leaving)Abort(error.Message);}
    }
    async Task AdvanceGraph(int response){
        var request=_durableRequest;if(request==null)return;
        string choice=response>=0&&response<request.Choices.Count?request.Choices[response].Id:"";
        DurableExecution!.Respond(request.Id,new("local",choice));await DriveGraph();
    }
    async Task DriveGraph(){
        Busy=true;try{
            while(Active&&!_leaving&&GraphExecution!=null){
                if(GraphExecution.State==StoryExecution.ExecutionState.ExternalWait){Line=null;var op=_durableInfo;if(op.Clock.Length>0&&_lastTimer!=op.OperationId){_lastTimer=op.OperationId;GraphSession!.BeforeAction();}
                    if(op.Clock.Length>0)await _durableHost!.WaitForDeadline(op.Clock,op.Deadline!.Value);else await _durableHost!.Pending(op.OperationId);
                    if(!Active||_leaving)return;DurableExecution!.Resume();continue;
                }
                if(GraphExecution.State==StoryExecution.ExecutionState.Finished){
                    string outcome=GraphExecution.Outcome;if(Array.IndexOf(Definition!.Outcomes,outcome)<0)throw new InvalidOperationException("Undeclared story outcome: "+outcome);
                    var deferred=GraphSession!.CaptureAfterCommit();_active=false;Line=null;Finished?.Invoke(Definition,outcome);
                    await GraphSession.AfterCommit(deferred,default);_durableHost?.Dispose();return;
                }
                var request=_durableRequest??throw new InvalidOperationException("No committed presentation request.");var beat=GraphExecution.ActiveBeat;
                var line=new StoryLine{Id=request.Id,Character=request.Speaker,Speaker=beat.Character,Text=request.Text,ContinuesDialogue=beat.Kind==StoryBeat.BeatKind.Choice&&_lastDialogue!=null};
                if(line.ContinuesDialogue){line.Text=_lastDialogue!.Text;line.Character=_lastDialogue.Character;line.Speaker=_lastDialogue.Speaker;}
                foreach(var choice in request.Choices)line.Responses.Add(new(){Text=choice.Text,IsAllowed=choice.Available});
                if(beat.Kind==StoryBeat.BeatKind.Dialogue)_lastDialogue=line;
                Line=line;LineReady?.Invoke(line);return;
            }
        }catch(Exception error){if(Active&&!_leaving)Abort(error.Message);}finally{Busy=false;}
    }
    void CancelGraph(){_durableHost?.Dispose();DurableExecution?.Detach();if(DurableExecution!=null){DurableExecution.DurableChanged-=DurableStateChanged;DurableExecution.NotificationFailed-=GraphSession!.NotifyDurableNotificationFailed;}_durableRequest=null;_lastDialogue=null;}
}
