using StoryGraphKit;
using Godot;
using System.Threading.Tasks;
namespace StoryGraphKit;
/// <summary>Wait for earlier parallel actions before continuing a conversation.</summary>
public partial class StoryFlowCommands : RefCounted
{
    readonly IStoryTaskEffects _effects;
    public StoryFlowCommands(IStoryTaskEffects effects){_effects=effects;}
    [StoryCallable("Flow.Join")]
    public Task Join()=>_effects.Join();
}
