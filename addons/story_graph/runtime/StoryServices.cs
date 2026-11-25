using Godot;
using System.Threading.Tasks;
namespace StoryGraphKit;
/// <summary>
/// Optional transaction bookkeeping for consumer state when using the built-in StoryHostAdapter.
/// For example, snapshot currency in Begin, keep a granted reward in Commit, and restore the snapshot
/// in Rollback. Implementations must supply the snapshot/undo logic; arbitrary effects are not reversed.
/// Custom adapters may manage their own transactions instead and leave StorySession.Services empty.
/// This is not a command registry: callable methods still require provider registration on the host.
/// </summary>
[Tool,GlobalClass]
public partial class StoryServices : Node
{
    /// <summary>Snapshot or stage consumer state before the root graph executes effects.</summary>
    public virtual void Begin(){}
    /// <summary>Commit consumer state when the root graph completes successfully.</summary>
    public virtual void Commit(){}
    /// <summary>Restore pending state on cancellation/failure; tolerate repeated cleanup calls.</summary>
    public virtual void Rollback(){}
}
public interface IStoryTaskEffects : IStoryEffects {Task Join();}
