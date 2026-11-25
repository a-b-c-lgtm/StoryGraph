using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;
using StoryGraphKit;
namespace StoryGraphSdkTests;
public static class AuthoringRegression
{
    static bool Rejects(Action action){try{action();return false;}catch(InvalidOperationException){return true;}}
    public static async Task Run(Node root,Action<bool,string> check){
        var fact=new FactDefinition{Id="authoring.ready",Title="Ready"};var catalog=new FactCatalog{Facts=new(){fact}};
        var condition=new StoryCondition{Catalog=catalog,Reads=new(){fact},Predicate=new(){Fact=fact}};
        var bare=new StorySession{Scope=root};root.AddChild(bare);check(!bare.Matches(condition)&&bare.State.Catalog==catalog,"Shared conditions work before the first graph initializes an optional state");check(!bare.HasFact(fact.Id)&&Rejects(()=>bare.HasFact("misspelled.fact")),"Identity lookups honor defaults and reject unknown fact IDs");bare.Free();
        var state=new StoryState{Catalog=catalog};int changes=0;state.Committed+=()=>changes++;
        check(!condition.Evaluate(state.Read),"Shared conditions read a declared canonical fact");
        state.Write(fact,true,"test");check(condition.Evaluate(state.Read)&&changes==1,"Typed writes notify state observers");
        var impostor=new FactDefinition{Id=fact.Id};condition.Predicate.Fact=impostor;
        check(Rejects(()=>condition.Evaluate(state.Read)),"A same-name replacement cannot bypass canonical fact permissions");
        condition.Predicate.Fact=fact;condition.Reads.Clear();check(Rejects(()=>condition.Evaluate(state.Read)),"Shared conditions reject undeclared fact reads");condition.Reads.Add(fact);
        condition.Predicate.Kind=StoryPredicate.PredicateKind.Not;condition.Predicate.Children.Add(condition.Predicate);check(condition.Errors().Any(e=>e.Contains("cyclic")),"Cyclic conditions fail validation instead of recursing");condition.Predicate.Children.Clear();condition.Predicate=new(){Fact=fact};
        var host=new StorySession{PersistentState=state,Scope=root};root.AddChild(host);
        var target=new Node2D();root.AddChild(target);var visibility=new StoryConditionVisibility{Session=host,Condition=condition,Target=target};root.AddChild(visibility);
        await root.ToSignal(root.GetTree(),SceneTree.SignalName.ProcessFrame);
        state.Write(fact,false,"test");check(!target.Visible,"Condition visibility refreshes on a state event without per-frame polling");
        state.Restore(new System.Collections.Generic.Dictionary<string,bool>{{fact.Id,true}},Array.Empty<string>());check(target.Visible,"Restore notifies condition projections");
        var identity=new StorySceneReference{Id="fixture.artwork"};var registry=new StoryBindings{Scope=root,Root=root};root.AddChild(registry);
        var binding=new StorySceneBinding{Definition=identity,Target=target};root.AddChild(binding);check(registry.Resolve(identity.Id)==target,"New scene bindings register in the scoped SDK registry");
        var duplicate=new StorySceneBinding{Definition=identity,Target=target};root.AddChild(duplicate);check(Rejects(()=>registry.Resolve(identity.Id)),"Duplicate binding identities fail fast");duplicate.Free();
        binding.Free();check(Rejects(()=>registry.Resolve(identity.Id)),"Removed scene bindings unregister without stale targets");
        binding=new(){Definition=identity,Target=target};root.AddChild(binding);
        var effects=new StorySceneEffects{Bindings=registry};root.AddChild(effects);
        var visibleCall=new StoryCall{CommandId="Godot.SetVisible"};visibleCall.Arguments[0].Reference=identity;visibleCall.Arguments[1].Boolean=false;
        check(!effects.ValidateStoryCall(visibleCall,root).Any(),"Optional native effects validate their own target requirements");
        await StoryCommandRegistry.Invoke(visibleCall,new GodotObject[]{effects});check(!target.Visible,"Native visibility command executes through the regular provider API");
        var badAnimation=new StoryCall{CommandId="Godot.PlayAnimation"};badAnimation.Arguments[0].Reference=identity;badAnimation.Arguments[1].Text="open";
        check(effects.ValidateStoryCall(badAnimation,root).Any(),"Native effect preflight rejects an incorrect node type");
        check(visibleCall.Help.Length>0&&badAnimation.Describe().Contains("Wait for"),"Provider help and rehearsal explain the command without invoking it");
        var input=new StoryInput{Name="amount",Kind=StoryArgument.ValueKind.Integer};
        var command=new StoryCall{CommandId="Fixture.ChangeTokens"};command.Arguments[0].Reference=new TestItem();command.Arguments[1].Boolean=true;command.Arguments[2].Input=input;
        StoryGraph Child()=>new(){Title="Child",Catalog=catalog,Inputs=new(){input},Beats=new(){new(){Id="entry",Kind=StoryBeat.BeatKind.Entry},new(){Id="effect",Kind=StoryBeat.BeatKind.Actions,Actions=new(){new(){Kind=StoryAction.ActionKind.CallCommand,Call=command}}},new(){Id="finish",Kind=StoryBeat.BeatKind.Finish}},Links=new(){new(){From="entry",To="effect"},new(){From="effect",To="finish"}}};
        var child=Child();
        var parent=new StoryGraph{Title="Parent",Catalog=catalog,Beats=new(){new(){Id="entry",Kind=StoryBeat.BeatKind.Entry},new(){Id="ten",Kind=StoryBeat.BeatKind.CallGraph,CalledGraph=child,InputValues=new(){new(){Input=input,Value=new(){Kind=StoryArgument.ValueKind.Integer,Integer=10}}}},new(){Id="thirty",Kind=StoryBeat.BeatKind.CallGraph,CalledGraph=child,InputValues=new(){new(){Input=input,Value=new(){Kind=StoryArgument.ValueKind.Integer,Integer=30}}}},new(){Id="finish",Kind=StoryBeat.BeatKind.Finish}},Links=new(){new(){From="entry",To="ten"},new(){From="ten",To="thirty",ResponseId="done"},new(){From="thirty",To="finish",ResponseId="done"}}};
        check(GraphValidator.Errors(parent).Count==0,"Two calls share a typed child graph with different values: "+string.Join("; ",GraphValidator.Errors(parent)));
        var previewEffects=new PreviewStoryEffects();var execution=new StoryExecution(parent,previewEffects);execution.Start();check(previewEffects.Calls.Last().Contains("10"),"First child receives its invocation-local value");execution.Advance();check(previewEffects.Calls.Last().Contains("30"),"Second child receives its own value rather than the previous call's value");execution.Advance();check(execution.State==StoryExecution.ExecutionState.Finished&&command.Arguments[2].Input==input,"Returning restores caller context without mutating authored arguments");
        var services=new TestServices();host.AddChild(services);host.Services=services;host.CommandProviders.Add(host.GetPathTo(services));
        check(await host.Run(new(){Id="fixture.inputs",Graph=parent,Outcomes=new[]{"done"}})&&services.CommittedCount==40,"Live nested calls resolve typed inputs and commit their durable operations");
        parent.Beats[1].InputValues.Clear();check(GraphValidator.Errors(parent).Any(e=>e.Contains("Missing required")),"Missing required child inputs fail preflight");
        parent.Beats[1].InputValues.Add(new(){Input=input,Value=new(){Kind=StoryArgument.ValueKind.Boolean}});check(GraphValidator.Errors(parent).Any(e=>e.Contains("incompatible")),"Mismatched input types fail preflight");
        parent.Beats[1].InputValues[0].Value=new(){Kind=StoryArgument.ValueKind.Integer,Integer=10};
        var copy=GraphCopy.Of(parent);check(copy.Beats[1].InputValues[0].Input==input&&copy.Beats[1].InputValues[0].Value!=parent.Beats[1].InputValues[0].Value,"Graph copies preserve input identities and isolate per-call values");
        var entryGraph=new StoryGraph{Catalog=catalog,Beats=new(){new(){Id="entry",Kind=StoryBeat.BeatKind.Entry},new(){Id="finish",Kind=StoryBeat.BeatKind.Finish}},Links=new(){new(){From="entry",To="finish"}}};
        var trigger=new StoryTrigger{Session=host,Repeat=StoryTrigger.RepeatPolicy.OncePerSceneInstance,Condition=condition,Definition=new(){Id="fixture.trigger",Graph=entryGraph,Outcomes=new[]{"done"}}};root.AddChild(trigger);
        check(await trigger.Run()&&!await trigger.Run(),"Once-per-instance triggers run only after a successful completion");
        trigger.Repeat=StoryTrigger.RepeatPolicy.EveryActivation;trigger.ReadyGate=_=>Task.FromResult(false);check(!await trigger.Run(),"A generic readiness gate can defer activation without changing state");
        trigger.Free();effects.Free();binding.Free();registry.Free();visibility.Free();target.Free();host.Free();
    }
}
