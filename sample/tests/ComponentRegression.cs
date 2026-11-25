using Godot;
using System;
using System.Threading.Tasks;
using StoryGraphKit;
namespace StoryGraphSdkTests;
public partial class ComponentActor : Node,IStoryControlTarget,IStorySpeakerSource
{
    public bool StoryControlsEnabled {get;set;}=true;
    public string DisplayName="Scene name";
    public event Action? SpeakerPresentationChanged;
    public bool HasSpeaker(CharacterDefinition definition)=>definition.Id=="fixture.actor";
    public StorySpeakerPresentation ResolveSpeaker(CharacterDefinition definition)=>new(DisplayName,definition.Portrait);
    public void Rename(string name){DisplayName=name;SpeakerPresentationChanged?.Invoke();}
}
public partial class ComponentEffects : Node,IStoryProviderSource
{
    public StoryAfterCommitQueue Queue=null!;public int Executed;
    public void CollectStoryProviders(System.Collections.Generic.List<GodotObject> providers)=>providers.Add(this);
    [StoryCallable("Fixture.Defer",Listed=false)] public void Defer()=>Queue.Enqueue(_=>{Executed++;return Task.CompletedTask;},this);
    [StoryCallable("Fixture.Fail",Listed=false)] public void Fail()=>throw new InvalidOperationException("Expected fixture failure");
}
public static class ComponentRegression
{
    public static async Task Run(Node root,Action<bool,string> check){
        var character=new CharacterDefinition{Id="fixture.actor",DisplayName="Default name"};
        var actor=new ComponentActor();root.AddChild(actor);var surface=new Control();root.AddChild(surface);var shield=new Control();surface.AddChild(shield);
        var host=new StorySession{Scope=root};var controls=new StoryControlScope{Targets=new(){actor}};host.AddChild(controls);
        host.AddChild(new StoryDialogueSurface{Surface=surface,InputShield=shield,BlockPointerInput=true});
        var speakers=new StoryCharacterBindings{Sources=new(){actor}};host.AddChild(speakers);
        var queue=new StoryAfterCommitQueue();host.AddChild(queue);var effects=new ComponentEffects{Queue=queue,Name="Effects"};host.AddChild(effects);host.CommandProviders.Add(new("Effects"));root.AddChild(host);
        StoryGraph Graph(bool hold,params StoryAction[] actions)=>new(){Catalog=host.State.Catalog??new(),Cast=new(){character},Beats=new(){new(){Id="entry",Kind=StoryBeat.BeatKind.Entry},new(){Id="actions",Kind=StoryBeat.BeatKind.Actions,Actions=new(actions)},new(){Id="hold",Kind=hold?StoryBeat.BeatKind.Dialogue:StoryBeat.BeatKind.Relay,Character=character,Text="Waiting"},new(){Id="finish",Kind=StoryBeat.BeatKind.Finish}},Links=new(){new(){From="entry",To="actions"},new(){From="actions",To="hold"},new(){From="hold",To="finish"}}};
        CutsceneDefinition Definition(StoryGraph graph)=>new(){Id=Guid.NewGuid().ToString("N"),Graph=graph,Outcomes=new[]{"done"},AllowCancel=true};
        StoryAction Call(string id)=>new(){Kind=StoryAction.ActionKind.CallCommand,Call=new(){CommandId=id}};
        var held=Definition(Graph(true));int snapshots=0;host.Capturing+=()=>snapshots++;
        check(await host.Start(held)&&!actor.StoryControlsEnabled&&shield.Visible,"Optional controls/surface work with the built-in adapter");
        check(host.CharacterContext.Resolve(character).Name=="Scene name","Generic speaker registration uses a consumer source");actor.Rename("Updated name");check(host.CharacterContext.Resolve(character).Name=="Updated name","Speaker source changes refresh registered presentation");
        check(snapshots>=1,"Snapshot observers are called at durable checkpoint boundaries");
        var other=new StorySession{Scope=root,PersistentState=new(){Catalog=held.Graph!.Catalog}};other.AddChild(new StoryControlScope{Targets=new(){actor}});root.AddChild(other);
        // Independent state permits overlapping sessions while leases protect the same controller.
        await other.Start(held);host.Cancel();check(!actor.StoryControlsEnabled,"Releasing one overlapping story does not unlock another's target");other.Cancel();check(actor.StoryControlsEnabled&&!shield.Visible,"Last lease restores original controls and hides the input shield");
        actor.StoryControlsEnabled=false;await host.Start(held);host.Cancel();check(!actor.StoryControlsEnabled,"A previously disabled controller stays disabled after cancellation");actor.StoryControlsEnabled=true;
        await host.Start(Definition(Graph(true,Call("Fixture.Defer"))));host.Cancel();await host.Start(Definition(Graph(false)));check(effects.Executed==0,"Cancellation discards queued work without leaking it into the next story");
        await host.Start(Definition(Graph(false,Call("Fixture.Defer"))));check(effects.Executed==1,"Deferred effects execute once after a successful root commit");
        bool observedBeforeEffect=false;void Completed()=>observedBeforeEffect=effects.Executed==1;host.Completed+=Completed;
        await host.Start(Definition(Graph(false,Call("Fixture.Defer"))));host.Completed-=Completed;check(observedBeforeEffect&&effects.Executed==2,"Root completion retains the existing ordering before deferred scene work");
        void DetachQueue()=>host.RemoveChild(queue);host.Completed+=DetachQueue;
        await host.Start(Definition(Graph(false,Call("Fixture.Defer"))));host.Completed-=DetachQueue;check(effects.Executed==3,"Committed work survives completion callbacks detaching its queue component");queue.RequestReady();host.AddChild(queue);
        await host.Start(Definition(Graph(false,Call("Fixture.Defer"),Call("Fixture.Fail"))));check(host.Faulted&&!actor.StoryControlsEnabled&&shield.Visible,"Failure retains modal/control ownership until dismissed");host.ClearFailure();check(actor.StoryControlsEnabled&&!shield.Visible&&effects.Executed==3,"Failure cleanup releases controls and discards pending effects");
        var image=new StoryImageView{Picture=new TextureRect(),CaptionLabel=new Label()};image.AddChild(image.Picture);image.AddChild(image.CaptionLabel);root.AddChild(image);using var texture=new GradientTexture2D();image.Present(new(){Texture=texture,Caption="Mixed case"});check(image.Picture.Texture==texture&&image.CaptionLabel.Text=="Mixed case","Reusable image controls preserve consumer-authored caption formatting");
        var provider=new StoryPresentationProvider{Session=host,Name="Illustrations"};host.AddChild(provider);provider.Elements["notice"]=provider.GetPathTo(image);provider.Images["example"]=new(){Texture=texture,Caption="Notice"};provider.RefreshTargets();provider.ShowImage("notice","example");check(image.Visible&&image.CaptionLabel.Text=="Notice","Illustration provider uses consumer slots/content with no host feature fields");
        var reference=new StorySceneReference{Id="fixture.image"};var binding=new StorySceneBinding{Definition=reference,Target=image};image.AddChild(binding);var registry=new StoryBindings{Root=image,Scope=root};root.AddChild(registry);var native=new StorySceneEffects{Bindings=registry};root.AddChild(native);
        var show=new StoryCall{CommandId="Godot.ShowImage"};show.Arguments[0].Reference=reference;show.Arguments[1].Reference=new StoryImageContent{Texture=texture,Caption="Typed illustration"};await StoryCommandRegistry.Invoke(show,new GodotObject[]{native});check(image.CaptionLabel.Text=="Typed illustration","Typed native image commands need no consumer-specific presentation code");native.Free();registry.Free();binding.Free();
        check(speakers.GetDisplayName(character)=="Updated name","Generic character-name queries share the live presentation context");
        var layout=new StoryCanvasLayout{DesignSize=new(400,200),Surfaces=new(){surface}};root.AddChild(layout);layout.Arrange();check(surface.Size==new Vector2(400,200),"Optional viewport layout arranges explicitly assigned surfaces");
        check(!controls.IsProcessing()&&!speakers.IsProcessing()&&!queue.IsProcessing()&&!layout.IsProcessing(),"Coordination components add no per-frame processing callbacks");
        var externalHost=new StorySession{Scope=root,PersistentState=new(){Catalog=held.Graph!.Catalog}};root.AddChild(externalHost);var externalScope=new StoryControlScope{Session=externalHost,Targets=new(){actor}};root.AddChild(externalScope);await externalHost.Start(held);externalHost.Free();check(actor.StoryControlsEnabled,"A sibling control scope releases when its assigned session exits");externalScope.Free();
        layout.Free();provider.Free();image.Free();other.Free();host.Free();check(actor.StoryControlsEnabled,"Component teardown leaves no control lease behind");surface.Free();actor.Free();
    }
}
