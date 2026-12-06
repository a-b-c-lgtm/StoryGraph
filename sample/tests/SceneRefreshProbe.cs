#if TOOLS
using Godot;
using System;
using System.Collections.Generic;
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
    public static async Task VerifySaveAndClose(Node owner, Action<bool, string> check)
    {
        const string scenePath = "res://" + "tests/StoryGraphSaveFixture.tscn";
        const string resourcePath = "res://" + "tests/StoryGraphSaveContainer.tres";
        var editor = EditorInterface.Singleton;
        var tree = owner.GetTree();
        string previousScene = editor.GetEditedSceneRoot().SceneFilePath;
        var panel = editor.GetEditorMainScreen().GetChildren().OfType<StoryGraphPanel>().Single();
        using var packed = new PackedScene();
        var scene = new Node { Name = "StoryGraphSaveFixture" };
        try
        {
            var trigger = new StoryTrigger { Name = "Trigger", Definition = new() { Graph = StoryPerformance.Graph(3) } };
            scene.AddChild(trigger);
            trigger.Owner = scene;
            check(packed.Pack(scene) == Error.Ok && ResourceSaver.Save(packed, scenePath) == Error.Ok,
                "Save a fixture with its story graph embedded in the scene");
        }
        finally { scene.Free(); }

        async Task Until(Func<bool> predicate)
        {
            for (int i = 0; i < 120 && !predicate(); i++)
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }

        static IEnumerable<Node> Nodes(Node node)
        {
            yield return node;
            foreach (var child in node.GetChildren(includeInternal: true))
                foreach (var next in Nodes(child)) yield return next;
        }

        async Task<StoryGraph> Open()
        {
            editor.OpenSceneFromPath(scenePath);
            await Until(() => editor.GetEditedSceneRoot()?.SceneFilePath == scenePath && panel.ContextScenePath == scenePath);
            var graph = editor.GetEditedSceneRoot().GetNode<StoryTrigger>("Trigger").Definition!.Graph!;
            panel.Open(graph);
            return graph;
        }

        async Task<ConfirmationDialog> ClosePrompt()
        {
            var tabs = Nodes(tree.Root).OfType<TabBar>()
                .First(tabBar => Enumerable.Range(0, tabBar.TabCount)
                    .Any(index => tabBar.GetTabTitle(index).Contains("StoryGraphSaveFixture", StringComparison.Ordinal)));
            int index = Enumerable.Range(0, tabs.TabCount)
                .Single(index => tabs.GetTabTitle(index).Contains("StoryGraphSaveFixture", StringComparison.Ordinal));
            tabs.EmitSignal(TabBar.SignalName.TabClosePressed, index);
            ConfirmationDialog? prompt = null;
            await Until(() => (prompt = Nodes(tree.Root).OfType<ConfirmationDialog>()
                .FirstOrDefault(dialog => dialog.Visible && dialog.GetOkButton().Text == "Save & Close")) != null);
            return prompt ?? throw new InvalidOperationException("Godot did not show the Save & Close prompt.");
        }

        var embedded = await Open();
        await TextTokenAuthoringRegression.SceneUndo(owner,embedded,check);
        embedded = await Open();
        string graphPath = embedded.ResourcePath;
        check(panel.Graph == embedded && StoryGraphAssets.SceneOwner(embedded) == scenePath,
            "The open workspace edits the graph owned by the scene tab");
        panel.AddBeat(StoryBeat.BeatKind.Relay);
        panel.Save();
        check(!panel.Dirty, "Saving from the workspace saves the owning scene and clears the graph's dirty state");
        panel.AddBeat(StoryBeat.BeatKind.Relay);
        int savedCount = embedded.Beats.Count;
        var save = await ClosePrompt();
        save.GetOkButton().EmitSignal(BaseButton.SignalName.Pressed);
        await Until(() => !editor.GetOpenScenes().Contains(scenePath) && panel.ContextScenePath != scenePath);
        check(!editor.GetOpenScenes().Contains(scenePath) && !panel.DirtyGraphs.Contains(embedded) &&
            !panel.GetNode<ConfirmationDialog>("SwitchGraph").Visible,
            "Godot Save & Close completes without a second StoryGraph prompt");
        check(StoryGraphAssets.Open(graphPath)?.Beats.Count == savedCount,
            "Reopening the saved scene preserves the graph edit");

        embedded = await Open();
        panel.AddBeat(StoryBeat.BeatKind.Relay);
        var discard = await ClosePrompt();
        var dontSave = Nodes(discard).OfType<Button>().Single(button => button.Text == "Don't Save");
        dontSave.EmitSignal(BaseButton.SignalName.Pressed);
        await Until(() => !editor.GetOpenScenes().Contains(scenePath) && panel.ContextScenePath != scenePath);
        check(!editor.GetOpenScenes().Contains(scenePath) && !panel.DirtyGraphs.Contains(embedded) &&
            !panel.GetNode<ConfirmationDialog>("SwitchGraph").Visible &&
            StoryGraphAssets.Open(graphPath)?.Beats.Count == savedCount,
            "Godot Don't Save discards the scene graph edit without prompting again");

        using var definition = new CutsceneDefinition { Graph = StoryPerformance.Graph(3) };
        check(ResourceSaver.Save(definition, resourcePath) == Error.Ok, "Save a fixture with its graph embedded in a resource");
        var external = GD.Load<CutsceneDefinition>(resourcePath);
        var graphInResource = external.Graph!;
        panel.Open(graphInResource);
        panel.AddBeat(StoryBeat.BeatKind.Relay);
        int externalCount = graphInResource.Beats.Count;
        var standalone = GD.Load<StoryGraph>("res://content/SignalHouse/Welcome.tres");
        panel.Open(standalone);
        var switchDialog = panel.GetNode<ConfirmationDialog>("SwitchGraph");
        switchDialog.GetOkButton().EmitSignal(BaseButton.SignalName.Pressed);
        var savedResource = ResourceLoader.Load<CutsceneDefinition>(resourcePath, cacheMode: ResourceLoader.CacheMode.IgnoreDeep);
        check(panel.Graph == standalone && !switchDialog.Visible && !panel.Dirty &&
            savedResource.Graph!.Beats.Count == externalCount,
            "Save in the StoryGraph prompt writes the containing resource and completes the switch");
        if (editor.GetEditedSceneRoot()?.SceneFilePath != previousScene)
        {
            editor.OpenSceneFromPath(previousScene);
            await Until(() => owner.IsInsideTree());
        }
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
