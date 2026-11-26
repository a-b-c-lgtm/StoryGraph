#if TOOLS
using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;
using StoryGraphKit;
using StoryGraphKit.Editor;
namespace StoryGraphSdkTests;
[Tool]
public partial class SceneRefreshProbe : Node
{
    // Model the replaced native root left behind by an external project reload,
    // then deliver the editor's real filesystem notification without changing tabs.
    public void ReplaceCachedRoot(){
        var panel=EditorInterface.Singleton.GetEditorMainScreen().GetChildren().OfType<StoryGraphPanel>().Single();
        var root=new Node{SceneFilePath=EditorInterface.Singleton.GetEditedSceneRoot().SceneFilePath};AddChild(root);
        panel.UseScene(root);root.Free();
        EditorInterface.Singleton.GetResourceFilesystem().EmitSignal(EditorFileSystem.SignalName.FilesystemChanged);
    }
    public static async Task Run(Node owner,Action<bool,string> check){
        var panel=GD.Load<PackedScene>("res://addons/story_graph/StoryGraphPanel.tscn").Instantiate<StoryGraphPanel>();owner.AddChild(panel);
        var root=GD.Load<PackedScene>("res://scenes/SignalHouse.tscn").Instantiate();owner.AddChild(root);
        var trigger=root.GetNode<StoryTrigger>("TalkToKeeper");root.RemoveChild(trigger);
        panel.UseScene(root);check(panel.Graph==null,"An initially empty scene has no selected graph");
        root.AddChild(trigger);panel.RefreshSceneContext();
        check(panel.Graph==trigger.Definition!.Graph&&panel.SceneInvocations.Count==2,"Late scene discovery selects and displays its graphs without a tab change");
        var graph=panel.Graph!;int original=graph.Beats.Count;panel.AddBeat(StoryBeat.BeatKind.Relay);
        var replacement=GD.Load<PackedScene>("res://scenes/SignalHouse.tscn").Instantiate();owner.AddChild(replacement);
        panel.UseScene(replacement);
        check(panel.Graph==graph&&panel.Dirty&&panel.CanUndo&&!panel.GetNode<ConfirmationDialog>("SwitchGraph").Visible,"Replacing the same scene retains its dirty graph and undo history without a switch prompt");
        panel.UndoDocument();check(graph.Beats.Count==original&&!panel.Dirty,"Preserved history can undo the edit after scene replacement");
        replacement.QueueFree();panel.SetLibraryMode(true);panel.RefreshSceneContext();
        check(panel.LibraryMode&&panel.Graph==graph,"Refreshing scene discovery preserves an explicit Library selection");
        panel.QueueFree();root.QueueFree();await owner.ToSignal(owner.GetTree(),SceneTree.SignalName.ProcessFrame);
    }
}
#endif
