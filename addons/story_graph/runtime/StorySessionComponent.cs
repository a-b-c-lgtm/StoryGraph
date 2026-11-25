using Godot;
using System;
namespace StoryGraphKit;
/// <summary>Optional editor-authored session component. Assign Session explicitly or place below it.
/// The host does not require or instantiate any presentation/gameplay components.</summary>
[Tool]
public abstract partial class StorySessionComponent : Node
{
    [Export] public StorySession? Session {get;set;}
    protected StorySession Host=>Session??throw new InvalidOperationException("Assign a StorySession or place this component below one.");
    bool _connected;
    public override void _Ready(){if(Engine.IsEditorHint())return;if(Session==null)for(Node? n=GetParent();n!=null;n=n.GetParent())if(n is StorySession host){Session=host;break;}ConnectSession();if(IsInstanceValid(Session)){_connected=true;Host.TreeExiting+=Disconnect;}}
    protected abstract void ConnectSession();
    protected abstract void DisconnectSession();
    void Disconnect(){if(!_connected)return;_connected=false;if(IsInstanceValid(Session))Host.TreeExiting-=Disconnect;DisconnectSession();}
    public override void _ExitTree(){if(!Engine.IsEditorHint())Disconnect();}
}
/// <summary>A scene-authored contributor of request-scoped command/query objects.</summary>
public interface IStoryProviderSource {void CollectStoryProviders(System.Collections.Generic.List<GodotObject> providers);}
