using System.Threading;
using System.Threading.Tasks;
using Godot;
using StoryGraphKit;
namespace StoryGraphSdkTests;
public partial class TestServices : StoryServices
{
    public int CommittedCount {get;private set;}int _pending;
    public override void Begin()=>_pending=CommittedCount;
    public override void Commit()=>CommittedCount=_pending;
    public override void Rollback()=>_pending=CommittedCount;
    [StoryCallable("Fixture.ChangeTokens")]
    public Task ChangeTokens(Resource entry,bool add,int quantity,CancellationToken cancellation){cancellation.ThrowIfCancellationRequested();_pending+=add?quantity:-quantity;return Task.CompletedTask;}
    public static StoryAction Change(Resource entry,bool add,int quantity){var call=new StoryCall{CommandId="Fixture.ChangeTokens"};call.Arguments[0].Reference=entry;call.Arguments[1].Boolean=add;call.Arguments[2].Integer=quantity;return new(){Kind=StoryAction.ActionKind.CallCommand,Call=call};}
}
