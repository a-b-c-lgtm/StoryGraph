using Godot;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
namespace StoryGraphKit;
/// <summary>Optional commands over native Godot nodes. Scenes own animation tracks, audio and artwork.
/// Binding identities can be reused across scenes; this provider contains no game policy.</summary>
[Tool,GlobalClass]
public partial class StorySceneEffects : Node,IStoryCommandAuthoring
{
    [Export] public StoryBindings Bindings {get;set;}=null!;
    [StoryCallable("Godot.SetVisible",Help="Resolve a scene binding to a CanvasItem and change its visibility.",Preview="Set the bound artwork visibility.")]
    public void SetVisible(StorySceneReference target,bool visible)=>Bindings.Resolve<CanvasItem>(target.Id).Visible=visible;
    [StoryCallable("Godot.ShowImage",Help="Present typed illustration content in a scene-bound StoryImageView.",Preview="Show the illustration and its caption.")]
    public void ShowImage(StorySceneReference target,StoryImageContent content)=>Bindings.Resolve<StoryImageView>(target.Id).Present(content);
    [StoryCallable("Godot.PlayAnimation",Help="Play an editor-authored non-looping AnimationPlayer clip; await its completion.",Preview="Wait for the bound AnimationPlayer clip to finish.")]
    public async Task PlayAnimation(StorySceneReference target,string clip,CancellationToken cancellation){using var name=new StringName(clip);bool finished=await StoryAnimationPlayback.Play(Bindings.Resolve<AnimationPlayer>(target.Id),name,cancellation);if(!finished)cancellation.ThrowIfCancellationRequested();}
    [StoryCallable("Godot.PlaySound",Help="Start an AudioStreamPlayer, AudioStreamPlayer2D or AudioStreamPlayer3D.",Preview="Start the bound audio player.")]
    public void PlaySound(StorySceneReference target){switch(Bindings.Resolve(target.Id)){case AudioStreamPlayer a:a.Play();break;case AudioStreamPlayer2D a:a.Play();break;case AudioStreamPlayer3D a:a.Play();break;default:throw new InvalidOperationException("Sound binding requires an audio player.");}}
    public IEnumerable<string> ValidateStoryCall(StoryCall call,Node scope){
        if(Bindings==null){yield return "Assign the scene binding registry.";yield break;}
        if(call.Arguments.Count==0||call.Arguments[0].Input!=null)yield break;
        if(call.Arguments[0].Reference is not StorySceneReference identity){yield return "Assign a scene reference.";yield break;}
        Node? node=null;string? error=null;try{node=Bindings.Resolve(identity.Id);}catch(Exception e){error=e.Message;}
        if(error!=null){yield return error;yield break;}
        if(node!=scope&&!scope.IsAncestorOf(node!)){yield return "Target belongs to another scene.";yield break;}
        if(call.CommandId=="Godot.SetVisible"&&node is not CanvasItem)yield return "Visibility requires a CanvasItem.";
        if(call.CommandId=="Godot.ShowImage"&&node is not StoryImageView)yield return "Image presentation requires a StoryImageView.";
        if(call.CommandId=="Godot.PlaySound"&&node is not (AudioStreamPlayer or AudioStreamPlayer2D or AudioStreamPlayer3D))yield return "Sound requires an audio player.";
        if(call.CommandId=="Godot.PlayAnimation"){
            if(node is not AnimationPlayer player){yield return "Animation requires an AnimationPlayer.";yield break;}
            if(call.Arguments.Count>1&&call.Arguments[1].Input==null){using var clip=new StringName(call.Arguments[1].Text);if(!player.HasAnimation(clip))yield return "Missing animation: "+clip;else if(player.GetAnimation(clip).LoopMode!=Animation.LoopModeEnum.None)yield return "Awaited animations must not loop.";}
        }
    }
}
