using Godot;
using System.Collections.Generic;
namespace StoryGraphKit;
/// <summary>Optional illustration/visibility provider over scene-authored slots. Content and aliases are
/// configured by the consumer; the session has no knowledge of this feature.</summary>
[Tool,GlobalClass]
public partial class StoryPresentationProvider : StorySessionComponent,IStoryCommandAuthoring
{
    [Export] public Godot.Collections.Dictionary<string,NodePath> Elements {get;set;}=new();
    [Export] public Godot.Collections.Dictionary<string,StoryImageContent> Images {get;set;}=new();
    readonly Dictionary<string,CanvasItem> _targets=new();
    protected override void ConnectSession(){RefreshTargets();Host.Began+=HideAll;Host.Completed+=HideAll;Host.Cancelled+=HideAll;Host.Failed+=Failed;}
    /// <summary>Call after programmatically changing Elements; normal editor authoring binds once on entry.</summary>
    public void RefreshTargets(){_targets.Clear();foreach(var pair in Elements)_targets.Add(pair.Key,GetNode<CanvasItem>(pair.Value));}
    void Failed(string error)=>HideAll();
    [StoryCallable("Presentation.ShowImage",Help="Show configured illustration content in a scene-authored image view.",Preview="Display the illustration until hidden or the conversation ends.")]
    public void ShowImage(string slot,string asset)=>((StoryImageView)_targets[slot]).Present(Images[asset]);
    [StoryCallable("Presentation.SetVisible")]
    public void SetVisible(string element,bool visible)=>_targets[element].Visible=visible;
    public void HideAll(){foreach(var target in _targets.Values)if(IsInstanceValid(target))target.Hide();}
    protected override void DisconnectSession(){Host.Began-=HideAll;Host.Completed-=HideAll;Host.Cancelled-=HideAll;Host.Failed-=Failed;}
    public IEnumerable<string> ValidateStoryCall(StoryCall call,Node scope){if(call.Arguments[0].Input!=null)yield break;string id=(string)StoryCommandRegistry.ConvertArgument(call.Arguments[0],typeof(string));var target=Elements.TryGetValue(id,out var path)?GetNodeOrNull<CanvasItem>(path):null;if(target==null||target!=scope&&!scope.IsAncestorOf(target))yield return "Missing or out-of-scene presentation slot: "+id;if(call.CommandId=="Presentation.ShowImage"){if(target is not StoryImageView)yield return "Image presentation requires a StoryImageView.";if(call.Arguments[1].Input==null&&!Images.ContainsKey((string)StoryCommandRegistry.ConvertArgument(call.Arguments[1],typeof(string))))yield return "Missing presentation content.";}}
}
