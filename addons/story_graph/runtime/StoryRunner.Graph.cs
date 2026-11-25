using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using StoryGraphKit;
namespace StoryGraphKit;
public partial class StoryRunner
{
    public bool AttachChoices {get;set;}=true;
    public StorySession? GraphSession {get;set;}
    public StoryExecution? GraphExecution {get;private set;}
    StoryLiveEffects? _graphEffects;bool _attachedChoice;StoryLine? _lastDialogue;
    async Task StartGraph(System.Collections.Generic.List<GodotObject> context,bool staged=false){
        try{
            _lastDialogue=null;
            if(GraphSession==null)throw new InvalidOperationException("Graph cutscenes require a bound StorySession.");
            var providers=context.Where(GodotObject.IsInstanceValid).Distinct().ToArray();
            using(var timing=_adapter.Measure("StoryPrepare")){
            _graphEffects=new StoryLiveEffects(GraphSession,providers,()=>Active&&!_leaving);
            GraphExecution=new StoryExecution(Definition!.Graph!,_graphEffects,_adapter.ReadFact,_adapter.WriteFact,call=>StoryCommandRegistry.Evaluate(call,providers),inputs:Definition.InputValues);
            foreach(var binding in StoryGraphCalls.Facts(Definition.Graph!))GraphExecution.Seed(binding.Fact,_adapter.ReadFact(binding.Fact));
            }
            if(staged){await PreparationFrame();if(!Active||_leaving)return;}
            GraphExecution.Start();await DriveGraph();
        }catch(Exception error){if(Active&&!_leaving)Abort(error.Message);}
    }
    async Task AdvanceGraph(int response){
        if(GraphExecution==null)return;
        if(response>=0){if(_attachedChoice)GraphExecution.Advance();if(GraphExecution.State==StoryExecution.ExecutionState.Choice)GraphExecution.Advance(response);}else GraphExecution.Advance();
        await DriveGraph();
    }
    async Task DriveGraph(){
        Busy=true;try{
            while(Active&&!_leaving&&GraphExecution!=null){
                if(GraphExecution.State==StoryExecution.ExecutionState.ExternalWait){Line=null;await _graphEffects!.LastCall;if(!Active||_leaving)return;GraphExecution.Advance();continue;}
                if(GraphExecution.State==StoryExecution.ExecutionState.Faulted)throw new InvalidOperationException(GraphExecution.Error);
                if(GraphExecution.State==StoryExecution.ExecutionState.Finished){
                    await _graphEffects!.Join();if(!Active||_leaving)return;
                    string outcome=GraphExecution.Outcome;if(Array.IndexOf(Definition!.Outcomes,outcome)<0)throw new InvalidOperationException("Undeclared story outcome: "+outcome);
                    using var timing=_adapter.Measure("StoryFinish");
                    PreparingSave?.Invoke();_adapter.Commit(Definition!,outcome);
                    var effects=_graphEffects;var deferred=GraphSession!.CaptureAfterCommit();
                    _active=false;Line=null;Finished?.Invoke(Definition!,outcome);await effects.AfterCommit(deferred);return;
                }
                var beat=GraphExecution.Current;_attachedChoice=AttachChoices&&GraphExecution.FollowingChoice!=null;
                var choice=beat.Kind==StoryBeat.BeatKind.Choice?beat:AttachChoices?GraphExecution.FollowingChoice:null;
                bool continuation=beat.Kind==StoryBeat.BeatKind.Choice&&_lastDialogue!=null;
                var line=new StoryLine{Id=beat.Id,Character=continuation?_lastDialogue!.Character:beat.Character?.Id??"",Speaker=continuation?_lastDialogue!.Speaker:beat.Character,Text=beat.Kind==StoryBeat.BeatKind.Dialogue?GraphExecution.RenderText():_lastDialogue?.Text??"Choose a response.",ContinuesDialogue=continuation};
                if(choice!=null)for(int i=0;i<choice.Choices.Count;i++){var item=choice.Choices[i];line.Responses.Add(new(){Text=item.Text,IsAllowed=item.Condition==null||GraphExecution.Read(item.Condition)==item.Expected});}
                if(beat.Kind==StoryBeat.BeatKind.Dialogue)_lastDialogue=line;
                Line=line;using(var timing=_adapter.Measure("StoryPresent"))LineReady?.Invoke(line);return;
            }
        }catch(Exception error){if(Active&&!_leaving)Abort(error.Message);}finally{Busy=false;}
    }
    void CancelGraph(){_graphEffects?.Cancel();GraphExecution?.Stop();_lastDialogue=null;}
}
