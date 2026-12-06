using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;
using StoryGraphKit;
#if TOOLS
using StoryGraphKit.Editor;
#endif
namespace StoryGraphSdkTests;
[Tool]
public partial class PackageRegression : Node
{
    int _checks;void Check(bool ok,string message){if(!ok)throw new Exception(message);_checks++;GD.Print("PASS · "+message);}
    async Task Frame()=>await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
    public override void _Ready()
    {
        if (OS.GetCmdlineUserArgs().Any(arg => arg is "--sdk-test" or "--sdk-durable-process" or
            "--sample-recovery" or "--story-dispatch-benchmark" or "--story-stress" or "--story-benchmark" or "--sdk-build-revision-fixtures" or
            "--sdk-write-revision-checkpoint" or "--sdk-verify-exported-revisions" or "--sdk-benchmark-exported-revisions"))
            Callable.From(Run).CallDeferred();
    }
    async void Run(){try{
        var args = OS.GetCmdlineUserArgs();
        int stress = Array.IndexOf(args, "--story-stress");
        if (stress >= 0)
        {
            try { await StoryStress.Run(this, args[(stress + 1)..]); }
            catch (Exception error) { GD.PrintErr(error); GetTree().Quit(1); return; }
            await Frame();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await Frame();
            Callable.From(FinishProcess).CallDeferred();
            return;
        }
        int dispatch = Array.IndexOf(args, "--story-dispatch-benchmark");
        if (dispatch >= 0) {
            StoryDispatchPerformance.Run(this,args[dispatch+1],args[dispatch+2]);
            await Frame();
            Callable.From(FinishProcess).CallDeferred();
            return;
        }
        int benchmark = Array.IndexOf(args, "--story-benchmark");
        if (benchmark >= 0) {
            await StoryPerformance.Run(this, args[benchmark+1], args[benchmark+2]);
            Callable.From(FinishProcess).CallDeferred();
            return;
        }
        if (ExportedRevisionRegression.Run(args, Check))
        {
            await Frame();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await Frame();
            Callable.From(FinishProcess).CallDeferred();
            return;
        }
        if(PlayableSamplesRegression.ProcessStage(OS.GetCmdlineUserArgs())){Callable.From(FinishProcess).CallDeferred();return;}
        if(DurableProcessRegression.Run(OS.GetCmdlineUserArgs())){Callable.From(FinishProcess).CallDeferred();return;}
        if(Engine.IsEditorHint()){
#if TOOLS
            await Editor();
#endif
        }else await Runtime();
        Callable.From(Finish).CallDeferred();
    }catch(Exception e){GD.PushError(e.ToString());GetTree().Quit(1);}}
    // Let async fixture locals and queued scene teardown unwind before collecting native wrappers.
    void FinishProcess(){GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();GetTree().Quit();}
    void Finish(){GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();GD.Print($"STORY GRAPH SDK PASSED · {_checks} checks");GetTree().Quit();}
    async Task Runtime(){
        StoryDispatchPerformance.Verify(this,Check);
        DurableRegression.Run(Check);
        CheckpointOwnershipRegression.Run(Check);
        SnapshotRegression.Run(Check);
        TextTokenAuthoringRegression.Copies(Check);
        await StoryStress.VerifyPreparation(this, Check);
        ExportedRevisionRegression.VerifyLiveChanges(Check);
        NotificationRegression.Run(Check);
        ReferenceHostRegression.Run(Check);
        Check(Enum.GetNames<StoryAction.ActionKind>().OrderBy(x=>x).SequenceEqual(new[]{"CallCommand","SetFact","Wait"}),"Core action schema contains only graph-engine operations");
        Check(typeof(StorySceneReference).GetProperty("Kind")==null,"Binding identities do not contain application-specific categories");
        Check(typeof(StorySession).GetProperty("Images")==null&&typeof(StorySession).GetProperty("Screen")==null&&typeof(StorySession).GetProperty("BlockPointerInput")==null,"Hosts do not own image effects or modal UI policy");
        var bare=new StorySession();AddChild(bare);Check(bare.FindChild("UI",true,false)==null,"A headless graph host creates no canvas or input shield");bare.QueueFree();
        await PlayableSamplesRegression.Run(this,Check);
        await ProfilingRegression.Run(this,Check);
        await PresentationRegression.Run(this,Check);
        await HostRegression.Run(this,Check);
        await ComponentRegression.Run(this,Check);
        await AuthoringRegression.Run(this,Check);
        var graph=GD.Load<StoryGraph>("res://content/SignalHouse/Welcome.tres");Check(GraphValidator.Errors(graph).Count==0,"New sample validates independently");
        var preview=new StoryExecution(graph,new PreviewStoryEffects(),pauseAtConditions:true);preview.Start();Check(preview.State==StoryExecution.ExecutionState.Condition,"Sandbox pauses at conditions");preview.ChooseCondition(false);Check(preview.State==StoryExecution.ExecutionState.Dialogue,"False branch can be rehearsed");preview.Advance();preview.Advance(0);Check(preview.State==StoryExecution.ExecutionState.ExternalWait,"Nested sample graph describes external calls without executing them");preview.Stop();
        var demo=GD.Load<PackedScene>("res://scenes/SignalHouse.tscn").Instantiate();AddChild(demo);await Frame();
        var session=demo.GetNode<StorySession>("StorySession");var trigger=demo.GetNode<StoryTrigger>("TalkToKeeper");var beacon=demo.GetNode<CanvasItem>("Tower/Beacon");
        Check(StoryHostIntegration.Current.Discover(demo,null).Count()==1,"Scene discovery finds the authored trigger");
        Check(StorySceneValidation.Errors(graph,demo,session).Count==0,"Native scene references validate");
        if(OS.GetCmdlineUserArgs().Contains("--capture-compact"))demo.GetNode<Button>("UI/Screen/Header/Options/Layout").EmitSignal(Button.SignalName.Pressed);
        var run=trigger.Run();Check(session.Active&&session.Execution!.State==StoryExecution.ExecutionState.Dialogue,"Live session displays the first line");
        Check(session.View!.Visible&&session.View.Speaker!.Text=="The Keeper"&&session.View.Portrait!.Texture!=null,"Editable dialogue scene shows speaker and portrait");
        session.Advance();Check(session.Execution!.State==StoryExecution.ExecutionState.Choice,"Live response buttons appear");
        if(OS.GetCmdlineUserArgs().Contains("--capture-sample")&&DisplayServer.GetName()!="headless"){
            await Frame();RenderingServer.ForceDraw();using var image=GetViewport().GetTexture().GetImage();image.SavePng("/private/tmp/story-graph-signal-house.png");
        }
        session.Advance(0);
        var dialogueDeadline=DateTime.UtcNow.AddSeconds(2);while(session.Execution!.State!=StoryExecution.ExecutionState.Dialogue&&DateTime.UtcNow<dialogueDeadline)await Frame();
        Check(beacon.Visible,"Nested graph invokes scene-bound command");Check(session.State.Read(graph.Catalog.Facts[0]),"Child suspension commits its completed fact segment");
        session.Advance();Check(await run,"Root completion succeeds");Check(session.State.Read(graph.Catalog.Facts[0]),"Root finish commits the canonical fact");
        run=trigger.Run();Check(session.Execution!.Current.Text.StartsWith("The beacon is shining"),"Return visit uses committed facts");Check(session.Cancel(),"Cancelable story may be interrupted");Check(!await run&&session.State.Read(graph.Catalog.Facts[0]),"Cancellation preserves earlier committed state");
        var before=session.Bindings!.Entries[0].Target;session.Bindings.Entries[0].Target=this;Check(StorySceneValidation.Errors(graph,demo,session).Any(e=>e.Contains("out-of-scene")),"Foreign scene targets are rejected");session.Bindings.Entries[0].Target=before;
        var unknown=new FactDefinition{Id="unknown"};bool rejected=false;try{session.State.Read(unknown);}catch(InvalidOperationException){rejected=true;}Check(rejected,"Unknown facts fail fast");
        var direct=new StoryCall{CommandId="Fixture.ChangeTokens"};
        Check(direct.Arguments.Count==3&&direct.Arguments[2].Kind==StoryArgument.ValueKind.Integer,"Selecting a command ID directly creates typed arguments without a command asset");
        direct.Arguments[0].Reference=new TestItem();direct.Arguments[1].Boolean=true;direct.Arguments[2].Integer=7;
        var directCopy=direct.Copy();directCopy.Arguments[2].Integer=9;
        Check(direct.CommandId==directCopy.CommandId&&direct.Arguments[2].Integer==7&&directCopy.Arguments[0].Reference==direct.Arguments[0].Reference,"Direct calls copy argument values independently while preserving canonical resources");
        const string directPath="user://direct-command-call.tres";
        Check(ResourceSaver.Save(direct,directPath)==Error.Ok,"Direct command calls save as normal graph-owned resources");
        var serialized=FileAccess.GetFileAsString(directPath);var restored=ResourceLoader.Load<StoryCall>(directPath,cacheMode:ResourceLoader.CacheMode.Ignore);
        Check(restored.CommandId==direct.CommandId&&restored.Arguments[2].Integer==7&&!serialized.Contains("StoryCommandDefinition"),"Saved command calls reload their ID and arguments without external command definitions");
        DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(directPath));
        var probe=new TestServices();var otherProbe=new TestServices();AddChild(probe);AddChild(otherProbe);
        bool missing=false,ambiguous=false;
        try{await StoryCommandRegistry.Invoke(direct,Array.Empty<GodotObject>());}catch(InvalidOperationException e){missing=e.Message.Contains("No scene provider");}
        try{await StoryCommandRegistry.Invoke(direct,new GodotObject[]{probe,otherProbe});}catch(InvalidOperationException e){ambiguous=e.Message.Contains("Ambiguous");}
        Check(missing&&ambiguous,"Keyless dispatch rejects missing providers and multiple instances of the same provider type");
        await StoryCommandRegistry.Invoke(direct,new GodotObject[]{probe,probe});probe.Commit();
        Check(probe.CommittedCount==7&&otherProbe.CommittedCount==0,"Keyless dispatch invokes the bound instance once even when it is registered twice");
        var unknownCall=new StoryCall{CommandId="Missing.Command"};Check(StoryCommandRegistry.Errors(unknownCall).Count>0,"An unknown direct command ID fails validation");
        probe.QueueFree();otherProbe.QueueFree();
        var standalone=new StorySession{Scope=this};AddChild(standalone);var fact=new FactDefinition{Id="test.fact"};var catalog=new FactCatalog{Facts=new(){fact}};
        StoryGraph Linear(params StoryAction[] actions)=>new(){Title="transaction test",Catalog=catalog,FactAccess=new(){new(){Fact=fact,Access=FactBinding.Permission.ReadWrite}},Beats=new(){new(){Id="entry",Kind=StoryBeat.BeatKind.Entry},new(){Id="actions",Kind=StoryBeat.BeatKind.Actions,Actions=new(actions)},new(){Id="finish",Kind=StoryBeat.BeatKind.Finish}},Links=new(){new(){From="entry",To="actions"},new(){From="actions",To="finish"}}};
        var wait=Linear(new(){Kind=StoryAction.ActionKind.SetFact,Fact=fact},new(){Kind=StoryAction.ActionKind.Wait,Seconds=.1});
        run=standalone.Run(new(){Graph=wait,AllowCancel=true,Outcomes=new[]{"done"}});Check(standalone.Active&&standalone.State.Read(fact),"Suspension commits the preceding fact segment");standalone.Cancel();Check(!await run&&standalone.State.Read(fact),"Cancellation retains committed fact segments");await Frame();
        var services=new TestServices();AddChild(services);standalone.Services=services;standalone.CommandProviders.Add(standalone.GetPathTo(services));var item=new TestItem();var inventory=Linear(TestServices.Change(item,true,3));
        Check(await standalone.Run(new(){Graph=inventory,Outcomes=new[]{"done"}})&&services.CommittedCount==3,"Inventory is supplied by a transactional game service");
        var cancelInventory=Linear(TestServices.Change(item,true,4),new(){Kind=StoryAction.ActionKind.Wait,Seconds=.1});run=standalone.Run(new(){Graph=cancelInventory,AllowCancel=true,Outcomes=new[]{"done"}});standalone.Cancel();Check(!await run&&services.CommittedCount==7,"Cancellation retains completed inventory operations");await Frame();
        var once=new StoryTrigger{Session=standalone,Definition=new(){Id="once.test",Graph=Linear(),Outcomes=new[]{"done"}}};AddChild(once);Check(await once.Run()&&!await once.Run(),"Once-only startup uses stable committed IDs");
        var state=new StoryState{Catalog=catalog};state.Restore(standalone.State.Facts,standalone.State.Completed);Check(state.HasCompleted("once.test"),"Committed state can be saved and restored by the host");
        demo.QueueFree();standalone.QueueFree();services.QueueFree();once.QueueFree();await Frame();
    }
#if TOOLS
    async Task Editor(){
        await PluginLifecycleRegression.Run(this,Check);
        await TextTokenAuthoringRegression.Inspector(this,Check);
        await SceneRefreshProbe.VerifySaveAndClose(this,Check);
        await SceneRefreshProbe.Run(this,Check);
        await LibraryDiscoveryRegression.Run(this,Check);
        var graph=GD.Load<StoryGraph>("res://content/SignalHouse/Welcome.tres");StoryGraphPanel? panel=null;
        for(int n=0;n<120&&panel==null;n++){panel=EditorInterface.Singleton.GetEditorMainScreen().GetChildren().OfType<StoryGraphPanel>().FirstOrDefault();await Frame();}
        Check(panel!=null,"Standalone editor plugin registers its workspace");
        var callPicker=new StoryCall();{
            var properties=callPicker.GetPropertyList();using var ownedProperties=(Godot.Collections.Array)properties;
            var property=properties.First(p=>p["name"].AsString()==nameof(StoryCall.CommandId));
            Check(property["hint"].AsInt32()==(int)PropertyHint.EnumSuggestion&&property["hint_string"].AsString().Contains("Fixture.ChangeTokens"),"The native Inspector offers registered commands directly on StoryCall");
        }
        Check(typeof(StorySession).GetProperty(nameof(StorySession.CommandProviders))!.PropertyType==typeof(Godot.Collections.Array<NodePath>),"The native host exposes a provider path list without routing keys");

        var root=GD.Load<PackedScene>("res://scenes/SignalHouse.tscn").Instantiate();AddChild(root);panel!.UseScene(root);panel.Open(graph);await Frame();
        Check(panel.SceneInvocations.Count==2,"Standalone editor discovers the new sample and its nested graph");Check(panel.AllSceneErrors().Count==0,"Standalone authoring scene validates");
        Check(panel.Canvas.GetChildren().OfType<GraphNode>().Any(n=>n.GetNode<TextureRect>("Body/Speaker/Portrait").Texture==graph.Cast[0].Portrait&&n.GetNode<TextureRect>("Body/Speaker/Portrait").Visible),"Dialogue graph nodes display the authored character portrait");
        var hidden=GD.Load<PackedScene>("res://addons/story_graph/StoryGraphPanel.tscn").Instantiate<StoryGraphPanel>();hidden.Hide();AddChild(hidden);hidden.Open(graph);await Frame();
        var connections=hidden.Canvas.GetConnectionList();using var ownedConnections=(Godot.Collections.Array)connections;Check(connections.Count==graph.Links.Count,"Connections are retained when the editor starts hidden");
        hidden.Play();hidden.Execution!.ChooseCondition(false);hidden.Execution.Advance();hidden.Execution.Advance(0);
        string checkpoint=hidden.ExportRehearsalCheckpoint();long operation=hidden.Execution.OperationSequence;hidden.StopPreview();hidden.RestoreRehearsalCheckpoint(checkpoint);
        Check(hidden.Execution!.CallDepth==1&&hidden.Execution.State==StoryExecution.ExecutionState.ExternalWait&&hidden.Execution.OperationSequence==operation,"Editor exports and restores a nested simulated wait with the same operation identity");hidden.StopPreview();hidden.QueueFree();
        var copy=GraphCopy.Of(graph);copy.Title="History probe";panel.Open(copy);int before=copy.Beats.Count;
        panel.AddBeat(StoryBeat.BeatKind.Relay);Check(copy.Beats.Count==before+1&&panel.Dirty,"Editing uses the independent graph history");panel.UndoEdit!();Check(copy.Beats.Count==before&&!panel.Dirty,"Undo restores the current graph");
        panel.Open(graph);panel.Open(copy);panel.RedoEdit!();Check(copy.Beats.Count==before+1,"Graph history survives switching conversations");panel.UndoEdit!();
        EditorInterface.Singleton.InspectObject(root.GetNode<StorySession>("StorySession"));await Frame();await Frame();
        var help=EditorInterface.Singleton.GetInspector().FindChild("StoryHostHelp",true,false);
        Check(help!=null,"Conversation hosts expose setup help in the native Inspector");
        var details=help!.GetNode<RichTextLabel>("Details");Check(!details.Visible&&details.Text.Contains("StoryHostAdapter")&&details.Text.Contains("Presentation Context"),"Host help starts collapsed and describes adapter/default property choices");
        help.GetNode<Button>("Toggle").ButtonPressed=true;Check(details.Visible,"Host setup details can be expanded without leaving the Inspector");
        var adapterButton=help.GetNode<Button>("InspectStoryAdapter");adapterButton.EmitSignal(Button.SignalName.Pressed);await Frame();
        Check(EditorInterface.Singleton.GetInspector().GetEditedObject()==root.GetNode<StorySession>("StorySession").Adapter,"Inspector navigation opens the explicitly assigned adapter node");
        EditorInterface.Singleton.InspectObject(null);root.QueueFree();await Frame();
    }
#endif
}
