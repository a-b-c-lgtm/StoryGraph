using Godot;
using System;
using System.Threading.Tasks;
using StoryGraphKit;
namespace StoryGraphSdkTests;
public static class PresentationRegression
{
    sealed class Controller : IStoryDialogueController
    {
        public StoryCharacterContext CharacterContext {get;}=new();
        public bool CanAdvanceDialogue {get;set;}=true;
        public bool HasDialogueFailure {get;set;}
        public int Advances,Selected=-1,Cancels;
        public StorySpeakerPresentation ResolveSpeaker(StoryLine line)=>CharacterContext.Resolve(line.Speaker,line.Character);
        public Task AdvanceDialogue(){Advances++;return Task.CompletedTask;}
        public Task<bool> SelectDialogueResponse(int index){Selected=index;return Task.FromResult(true);}
        public bool CancelDialogue(){Cancels++;return true;}
        public void ClearDialogueFailure(){HasDialogueFailure=false;}
    }
    public static async Task Run(Node host,Action<bool,string> check){
        var defaults=GD.Load<CharacterDefinition>("res://content/SignalHouse/Keeper.tres");
        var character=new CharacterDefinition{Id="presentation.test",DisplayName="Default name",Portrait=defaults.Portrait};
        var controller=new Controller();var other=new StoryCharacterContext();
        var view=GD.Load<PackedScene>("res://addons/story_graph/runtime/Dialogue.tscn").Instantiate<StoryDialogueView>();host.AddChild(view);view.Bind(controller);
        var line=new StoryLine{Speaker=character,Character=character.Id,Text="A question that reveals over time."};line.Responses.Add(new(){Text="Unavailable",IsAllowed=false});line.Responses.Add(new(){Text="Available"});
        view.Present(line);check(view.SpeakerName==character.DisplayName&&view.Portrait!.Texture==character.Portrait,"Reusable view resolves the character's default portrait and name");
        check(view.Revealing&&!view.Responses!.Visible,"Responses wait for the shared text reveal");
        int revealed=view.TextArea!.VisibleCharacters;var generated=new GradientTexture2D();controller.CharacterContext.SetOverride(character,"Chosen name",generated);
        check(view.SpeakerName=="Chosen name"&&view.Portrait!.Texture==generated&&view.TextArea.VisibleCharacters==revealed,"Appearance overrides update a displayed line without restarting its text");
        check(character.Portrait==defaults.Portrait&&character.DisplayName=="Default name","Runtime overrides leave authored defaults unchanged");
        check(other.Resolve(character).Portrait==defaults.Portrait,"Presentation overrides are isolated between contexts");
        controller.CharacterContext.SetOverride(character,displayName:"???",portrait:generated,hidePortrait:true);
        check(!view.Portrait!.Visible&&view.SpeakerName=="???","Explicit portrait hiding does not fall back to the default");
        controller.CharacterContext.ClearOverride(character);check(view.Portrait!.Texture==defaults.Portrait,"Clearing an override restores the default portrait");
        using(var provider=controller.CharacterContext.RegisterResolver(character,controller,()=>new("Actor name",generated))){
            check(view.SpeakerName=="Actor name"&&view.Portrait!.Texture==generated,"Games can register live character presentation through a neutral resolver");
            controller.CharacterContext.SetOverride(character,portrait:defaults.Portrait);check(view.Portrait!.Texture==defaults.Portrait,"An explicit override takes precedence over a live resolver");controller.CharacterContext.ClearOverride(character);
        }
        check(view.Portrait!.Texture==defaults.Portrait,"Disposing a scene resolver removes its appearance binding");
        await view.Advance();check(!view.Revealing&&view.Responses!.Visible,"Continue finishes reveal before advancing the conversation");
        var disabled=view.Responses!.GetNode<Button>("Response0");var enabled=view.Responses.GetNode<Button>("Response1");
        check(disabled.Disabled&&disabled.FocusMode==Control.FocusModeEnum.None&&enabled.HasFocus(),"Response focus skips unavailable options for keyboard and controller users");
        check(!await view.Choose(0)&&!await view.Choose(99)&&await view.Choose(1)&&controller.Selected==1,"Shared choice handling rejects invalid and disabled responses");
        view.Present(new(){Speaker=character,Character=character.Id,Text=line.Text,ContinuesDialogue=true,Responses={new(){Text="One response"}}});
        check(ReferenceEquals(disabled,view.Responses.GetNode<Button>("Response0"))&&!enabled.Visible&&enabled.FocusMode==Control.FocusModeEnum.None,"Response controls are reused and inactive buttons cannot receive focus");
        var moved=view.Portrait!;moved.GetParent().RemoveChild(moved);view.AddChild(moved);moved.Position=new(700,0);
        controller.CharacterContext.SetOverride(character,portrait:generated);check(moved.Texture==generated,"Moving a portrait control does not break its exported reference");
        view.Present(new(){Speaker=character,Character=character.Id,Text="Continue",ContinuesDialogue=true});await view.Advance();check(controller.Advances==1,"Shared continue handling delegates progression to the host");
        view.ShowError("An example error");controller.HasDialogueFailure=true;await view.Advance();check(!controller.HasDialogueFailure,"Shared error presentation delegates recovery to the host");
        view.Unbind();controller.CharacterContext.SetOverride(character,"No listener",defaults.Portrait);check(view.SpeakerName==view.ErrorCaption,"Unbinding removes presentation change subscriptions");
        bool duplicate=false;try{other.SetOverride(new(){Id=character.Id});}catch(InvalidOperationException){duplicate=true;}check(duplicate,"Ambiguous character resources fail at registration");
        var graph=new StoryGraph{Catalog=new FactCatalog(),Cast=new(){new(){Id="missing.portrait",DisplayName="Missing"}}};check(GraphValidator.Warnings(graph).Count==1,"Validation identifies missing default portraits without requiring game code");
        var prefab=GD.Load<PackedScene>("res://addons/story_graph/runtime/Conversation.tscn").Instantiate<StorySession>();
        check(prefab.PresentationContext==null&&prefab.PersistentState==null,"Inspecting an unloaded conversation does not construct runtime presentation or campaign state");
        host.AddChild(prefab);prefab.Scope=host;
        prefab.ConversationScene=GD.Load<PackedScene>("res://scenes/CompactConversation.tscn");
        var flow=new StoryGraph{Catalog=new FactCatalog(),Cast=new(){defaults},Beats=new(){new(){Id="entry",Kind=StoryBeat.BeatKind.Entry},new(){Id="say",Kind=StoryBeat.BeatKind.Dialogue,Character=defaults,Text="Different layout, same controller."},new(){Id="finish",Kind=StoryBeat.BeatKind.Finish}},Links=new(){new(){From="entry",To="say"},new(){From="say",To="finish"}}};
        var run=prefab.Run(new(){Graph=flow,Outcomes=new[]{"done"},AllowCancel=true});
        check(prefab.View!.Portrait==prefab.View.GetNode<TextureRect>("Margin/Rows/Content/Portrait")&&prefab.View.Portrait!.GetIndex()==1,"An assigned conversation scene controls portrait placement");
        check(prefab.View.SpeakerName==defaults.DisplayName,"The default conversation prefab runs with a replacement view scene");prefab.Cancel();check(!await run,"The reusable conversation prefab preserves cancellation");
        // Native scene teardown can disconnect these delegates before _ExitTree.
        foreach(var connection in view.ContinueButton!.GetSignalConnectionList(BaseButton.SignalName.Pressed))view.ContinueButton.Disconnect(BaseButton.SignalName.Pressed,connection["callable"].AsCallable());
        foreach(var connection in view.GetSignalConnectionList(CanvasItem.SignalName.VisibilityChanged))view.Disconnect(CanvasItem.SignalName.VisibilityChanged,connection["callable"].AsCallable());
        view.QueueFree();prefab.QueueFree();await host.ToSignal(host.GetTree(),SceneTree.SignalName.ProcessFrame);
        check(!GodotObject.IsInstanceValid(view),"Dialogue teardown tolerates signals already disconnected by native scene cleanup");
    }
}
