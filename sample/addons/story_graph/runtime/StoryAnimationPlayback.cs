using Godot;
using System;
using System.Threading.Tasks;
using System.Threading;
namespace StoryGraphKit;
// Await native animations without leaving a dangling signal waiter on scene exit.
public static class StoryAnimationPlayback
{
    public static async Task<bool> Play(AnimationPlayer player,StringName clip,CancellationToken cancellation=default){
        if(cancellation.IsCancellationRequested)return false;
        if(!player.IsInsideTree()||!player.HasAnimation(clip))throw new InvalidOperationException($"Missing animation '{clip}' on {player.Name}.");
        if(player.GetAnimation(clip).LoopMode!=Animation.LoopModeEnum.None)throw new InvalidOperationException($"Animation {clip} must finish; looping clips cannot be awaited.");
        var done=new TaskCompletionSource<bool>();
        void Finished(StringName name){if(name==clip)done.TrySetResult(true);}
        void Exited()=>done.TrySetResult(false);
        using var cancel=cancellation.Register(()=>done.TrySetResult(false));
        player.AnimationFinished+=Finished;player.TreeExiting+=Exited;player.Play(clip);
        try{return await done.Task;}finally{if(GodotObject.IsInstanceValid(player)){player.AnimationFinished-=Finished;player.TreeExiting-=Exited;}}
    }
    public static void Sample(AnimationPlayer player,StringName clip,double seconds){
        if(player.AssignedAnimation!=clip.ToString())player.Play(clip);
        player.Pause();player.Seek(seconds,true);
    }
}
