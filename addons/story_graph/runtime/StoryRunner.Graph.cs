using Godot;
using StoryGraphKit.Diagnostics;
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
        using (StoryActivationTrace.Enter("copy committed presentation to session"))
        {
            _durableInfo=change.Info;
            _durableRequest=!change.Info.IsTerminal&&!change.Info.PresentationCompleted&&change.Info.State is StoryExecution.ExecutionState.Dialogue or StoryExecution.ExecutionState.Choice?DurableExecution!.Presentation:null;
        }
        using (StoryActivationTrace.Enter("session durable change callbacks"))
            GraphSession!.NotifyDurableChanged(change);
    }
    async Task StartGraph(List<GodotObject> context, bool staged, Func<bool> current)
    {
        try
        {
            var definition = Definition!;
            var graph = definition.Graph!;
            StoryResourceCheckpointBindings bindings;
            StoryDurableCheckpoint? saved;
            using (staged ? Diagnostics.StoryProfiler.Measure("activation slice", graph) : default)
            {
                if (DurableExecution != null)
                {
                    DurableExecution.DurableChanged -= DurableStateChanged;
                    DurableExecution.NotificationFailed -= GraphSession!.NotifyDurableNotificationFailed;
                }
                _durableRequest = null; _lastTimer = ""; _lastDialogue = null;
                if (GraphSession == null) throw new InvalidOperationException("Assign a StorySession.");
                using (StoryActivationTrace.Enter("resource binding dispatch")) bindings = BuildBindings(definition);
                using (Diagnostics.StoryProfiler.Measure("checkpoint load", graph))
                    saved = _adapter.LoadCheckpoint(definition);
            }
            if (staged) { await PreparationFrame(); if (!current() || !Active) return; }

            using (staged ? Diagnostics.StoryProfiler.Measure("activation slice", graph) : default)
            {
                using (StoryActivationTrace.Enter("create durable host"))
                    _durableHost = new(GraphSession, context.Where(GodotObject.IsInstanceValid).Distinct().ToArray(), bindings);
                using (StoryActivationTrace.Enter("construct durable runner"))
                {
                    DurableExecution = new(graph, bindings, new StoryAdapterDurableStore(_adapter, definition, saved?.Revision ?? 0),
                        _durableHost, saved?.Execution ?? Guid.NewGuid().ToString("N"), saved?.Scope ?? definition.Id,
                        inputs: definition.InputValues) { AttachChoices = AttachChoices };
                    DurableExecution.DurableChanged += DurableStateChanged;
                    DurableExecution.NotificationFailed += GraphSession.NotifyDurableNotificationFailed;
                }
            }
            if (staged) { await PreparationFrame(); if (!current() || !Active) return; }

            if (staged && saved == null)
            {
                using (Diagnostics.StoryProfiler.Measure("activation slice", graph))
                using (Diagnostics.StoryProfiler.Measure("staged interpreter start", graph))
                    DurableExecution.BeginStagedStart();
                await PreparationFrame();
                if (!current() || !Active) return;

                using (Diagnostics.StoryProfiler.Measure("activation slice", graph))
                using (Diagnostics.StoryProfiler.Measure("staged presentation setup", graph))
                    DurableExecution.PrepareStagedPresentation();
                await PreparationFrame();
                if (!current() || !Active) return;

                using (Diagnostics.StoryProfiler.Measure("activation slice", graph))
                using (Diagnostics.StoryProfiler.Measure("first durable segment", graph))
                    DurableExecution.FinishStagedStart();
            }
            else
            {
                using (staged ? Diagnostics.StoryProfiler.Measure("activation slice", graph) : default)
                using (Diagnostics.StoryProfiler.Measure("first durable segment", graph))
                {
                    if (saved != null) { DurableExecution.Restore(saved); DurableExecution.Resume(); }
                    else DurableExecution.Start();
                }
            }
            if (staged) { await PreparationFrame(); if (!current() || !Active) return; }

            // DriveGraph may await an authored operation. Count only the owner-thread
            // work before it returns control, rather than the operation's wall time.
            Task drive;
            using (staged ? Diagnostics.StoryProfiler.Measure("activation slice", graph) : default)
            using (StoryActivationTrace.Enter("deliver first line"))
                drive = DriveGraph();
            await drive;
        }
        catch(Exception error){if(current()&&Active&&!_leaving)Abort(error.Message);}
    }

    static StoryResourceCheckpointBindings BuildBindings(CutsceneDefinition definition)
    {
        using var timing = Diagnostics.StoryProfiler.Measure("durable resource bindings", definition.Graph);
        var resources = new Dictionary<Resource,string>();
        void Register(Resource resource)
        {
            if (resources.ContainsKey(resource)) return;
            resources.Add(resource, resource.ResourcePath.Length > 0 ? resource.ResourcePath : definition.Id + "/binding/" + resources.Count);
        }
        foreach (var graph in StoryGraphCalls.Graphs(definition.Graph!))
        {
            Register(graph);
            foreach (var beat in graph.Beats)
            {
                foreach (var action in beat.Actions)
                    if (action.Call != null)
                        foreach (var argument in action.Call.Arguments)
                            if (argument.Reference != null) Register(argument.Reference);
                foreach (var input in beat.InputValues)
                    if (input.Value.Reference != null) Register(input.Value.Reference);
            }
            foreach (var input in graph.Inputs)
                if (input.DefaultValue?.Reference != null) Register(input.DefaultValue.Reference);
        }
        foreach (var input in definition.InputValues)
            if (input.Value.Reference != null) Register(input.Value.Reference);
        return new(r => resources.TryGetValue(r, out var id) ? id : throw new InvalidOperationException("Unbound durable resource."),
            id => resources.FirstOrDefault(pair => pair.Value == id).Key ?? throw new InvalidOperationException("Unresolved durable resource: " + id));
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
