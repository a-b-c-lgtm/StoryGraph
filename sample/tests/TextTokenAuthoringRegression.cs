using Godot;
using StoryGraphKit;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
#if TOOLS
using StoryGraphKit.Editor;
#endif

namespace StoryGraphSdkTests;

internal static class TextTokenAuthoringRegression
{
    public static void Copies(Action<bool,string> check)
    {
        var graph=StoryPerformance.Graph(3);var beat=graph.Beats[1];beat.Text="Hello {speaker}";
        beat.TextTokens.Add(null!);
        var missing=GraphCopy.Of(graph);
        check(missing.Beats[1].TextTokens.Count==1&&missing.Beats[1].TextTokens[0]==null,
            "Graph copies preserve the empty text-token slot created by the Inspector");
        var token=new StoryTextToken{ResourceName="Speaker token",ResourceLocalToScene=true,Placeholder="{speaker}"};
        beat.TextTokens.Add(token);
        var incomplete=GraphCopy.Of(graph).Beats[1].TextTokens;
        check(incomplete.Count==2&&incomplete[0]==null&&incomplete[1]!=token&&incomplete[1].Call==null&&
            incomplete[1].Placeholder==token.Placeholder&&incomplete[1].ResourceName==token.ResourceName&&incomplete[1].ResourceLocalToScene,
            "An unfinished text token keeps its metadata and missing query in a detached copy");
        var view=GraphCopy.InspectBeat(beat);
        var executionView=GraphCopy.ForExecution(graph,isolateInputs:true);
        check(view.TextTokens[0]==null&&view.TextTokens[1].Call==null&&executionView.Beats[1].TextTokens[0]==null&&executionView.Beats[1].TextTokens[1].Call==null,
            "Detached beat and execution-copy remapping tolerate incomplete text tokens");
        check(GraphValidator.Errors(graph).Any(error=>error.Contains("token")||error.Contains("command")),
            "Incomplete text tokens remain validation errors instead of becoming valid by copying");
        const string path="user://storygraph-text-token-authoring-regression.tres";
        try{
            check(ResourceSaver.Save(graph,path)==Error.Ok,"An unfinished text-token edit can be saved");
            var reloaded=ResourceLoader.Load<StoryGraph>(path,cacheMode:ResourceLoader.CacheMode.IgnoreDeep);
            check(reloaded.Beats[1].TextTokens.Count==2&&reloaded.Beats[1].TextTokens[0]==null&&reloaded.Beats[1].TextTokens[1].Call==null,
                "Saving and reloading preserves empty token slots and an unassigned query");
        }finally{DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(path));}
        beat.TextTokens.RemoveAt(0);token.Call=NameQuery(graph.Cast[0]);
        var copied=GraphCopy.Of(graph);var copiedToken=copied.Beats[1].TextTokens[0];
        check(copiedToken!=token&&copiedToken.Call!=token.Call&&copiedToken.Call.Arguments[0]!=token.Call.Arguments[0]&&copiedToken.Call.Arguments[0].Reference==graph.Cast[0],
            "Complete text tokens copy calls and arguments while preserving canonical character assets");
        var preview=new StoryExecution(copied,new PreviewStoryEffects());preview.Start();
        check(GraphValidator.Errors(copied).Count==0&&preview.RenderText()=="Hello Keeper",
            "A configured text token still validates and renders after copying");
        preview.Stop();
    }
    static StoryCall NameQuery(CharacterDefinition character)
    {
        var call=new StoryCall{CommandId="Characters.Name"};call.Arguments[0].Reference=character;return call;
    }
#if TOOLS
    public static async Task Inspector(Node owner,Action<bool,string> check)
    {
        var editor=EditorInterface.Singleton;
        var panel=editor.GetEditorMainScreen().GetChildren().OfType<StoryGraphPanel>().Single();
        var previous=panel.Graph;
        var graph=StoryPerformance.Graph(3);graph.Title="Text token Inspector regression";graph.Beats[1].Text="Hello {speaker}";
        var initial=GraphCopy.Of(graph);panel.Open(graph);
        async Task Frames(){for(int i=0;i<8;i++)await owner.ToSignal(owner.GetTree(),SceneTree.SignalName.ProcessFrame);}
        static IEnumerable<Node> Nodes(Node node){yield return node;foreach(var child in node.GetChildren(includeInternal:true))foreach(var next in Nodes(child))yield return next;}
        async Task Edit(Resource resource,string property,Variant value){
            editor.InspectObject(resource);await Frames();
            var field=Nodes(editor.GetInspector()).OfType<EditorProperty>().FirstOrDefault(item=>item.GetEditedProperty()==property);
            check(field!=null,"Native Inspector exposes "+property+" on the authored resource");
            field!.EmitChanged(property,value);await Frames();
        }
        try{
            await Edit(graph.Beats[1],nameof(StoryBeat.TextTokens),Variant.From(new Godot.Collections.Array<StoryTextToken>{null!}));
            check(graph.Beats[1].TextTokens.Count==1&&graph.Beats[1].TextTokens[0]==null&&panel.Dirty&&panel.HasDocumentUndo(),
                "Adding an empty text-token slot through the native Inspector records undo without throwing");
            panel.UndoDocument();await Frames();
            check(graph.Beats[1].TextTokens.Count==0&&!panel.Dirty&&panel.HasDocumentRedo(),
                "Undo removes the new text-token slot and restores the saved document state");
            panel.RedoDocument();await Frames();
            check(graph.Beats[1].TextTokens.Count==1&&graph.Beats[1].TextTokens[0]==null&&panel.Dirty,
                "Redo restores the incomplete text-token slot");
            await Edit(graph.Beats[1],nameof(StoryBeat.TextTokens),Variant.From(new Godot.Collections.Array<StoryTextToken>{new()}));
            check(graph.Beats[1].TextTokens[0]!=null&&graph.Beats[1].TextTokens[0].Call==null,
                "Creating the text-token resource through the Inspector preserves its unassigned query");
            await Edit(graph.Beats[1].TextTokens[0],nameof(StoryTextToken.Placeholder),"{speaker}");
            await Edit(graph.Beats[1].TextTokens[0],nameof(StoryTextToken.Call),NameQuery(graph.Cast[0]));
            check(GraphValidator.Errors(graph).Count==0,"Completing the new token through the Inspector produces a valid graph");
            panel.UndoDocument();await Frames();
            check(graph.Beats[1].TextTokens[0].Call==null&&graph.Beats[1].TextTokens[0].Placeholder=="{speaker}",
                "Undo of query assignment restores a partially configured text token safely");
            panel.RedoDocument();await Frames();
            check(GraphValidator.Errors(graph).Count==0&&graph.Beats[1].TextTokens[0].Call.Arguments[0].Reference==graph.Cast[0],
                "Redo restores the token query and its canonical character argument");
        }finally{
            editor.InspectObject(null);panel.RestoreSnapshot(initial);if(previous!=null)panel.Open(previous);await Frames();
        }
    }
    public static async Task SceneUndo(Node owner,StoryGraph graph,Action<bool,string> check)
    {
        var editor=EditorInterface.Singleton;var tree=editor.GetBaseControl().GetTree();
        var panel=editor.GetEditorMainScreen().GetChildren().OfType<StoryGraphPanel>().Single();
        var scene=editor.GetEditedSceneRoot();string path=scene.SceneFilePath;
        string initial=GraphFingerprint.Of(graph);
        async Task Frames(int count=8){for(int i=0;i<count;i++)await owner.ToSignal(tree,SceneTree.SignalName.ProcessFrame);}
        static IEnumerable<Node> Nodes(Node node){yield return node;foreach(var child in node.GetChildren(true))foreach(var next in Nodes(child))yield return next;}
        async Task AddToken(){
            var beat=graph.Beats[1];panel.Canvas.GetNode<GraphNode>("b"+beat.Id).EmitSignal(GraphNode.SignalName.NodeSelected);
            editor.InspectObject(beat);await Frames();
            var field=Nodes(editor.GetInspector()).OfType<EditorProperty>().Single(item=>item.GetEditedProperty()==nameof(StoryBeat.TextTokens));
            var fold=Nodes(field).OfType<Button>().First();
            if(!fold.ButtonPressed){fold.ButtonPressed=true;fold.EmitSignal(BaseButton.SignalName.Pressed);await Frames();}
            var add=Nodes(field).OfType<Button>().Single(button=>button.Text=="Add Element");
            add.GrabFocus();add.EmitSignal(BaseButton.SignalName.Pressed);await Frames();
            check(graph.Beats[1]==beat&&beat.TextTokens.Count==1&&beat.TextTokens[0]==null&&panel.Dirty&&editor.GetUnsavedScenes().Contains(path),
                "The real Inspector Add Element button edits a scene token without detaching its resource or losing the unsaved indication");
        }
        async Task KeyUndo(bool redo=false){
            Input.ParseInputEvent(new InputEventKey{Pressed=true,Keycode=Key.Z,MetaPressed=true,ShiftPressed=redo});await Frames();
        }
        void Clean(string message)=>check(GraphFingerprint.Of(graph)==initial&&!panel.Dirty&&!editor.IsObjectEdited(graph)&&!editor.GetUnsavedScenes().Contains(path),message);
        editor.SetMainScreenEditor("Story Graph");await Frames();
        check(!panel.Dirty&&!editor.GetUnsavedScenes().Contains(path),"The embedded token fixture starts with a clean graph and scene");
        await AddToken();await KeyUndo();
        Clean("Command-Z after adding a text token restores the graph fingerprint and clears the scene's unsaved state");
        check(editor.GetInspector().GetEditedObject()==graph.Beats[1],"Keyboard undo keeps the Inspector on the live dialogue resource");
        await KeyUndo(redo:true);
        check(graph.Beats[1].TextTokens.Count==1&&panel.Dirty&&editor.GetUnsavedScenes().Contains(path),"Command-Shift-Z restores the token and the scene's unsaved indication");
        await KeyUndo();Clean("Undoing the redone token returns both document and scene to their saved state");

        // Saving with an unfinished token is allowed. Undo across that save must
        // remain dirty, and redo must return to the newly saved checkpoint.
        await AddToken();panel.Save();await Frames();
        check(!panel.Dirty&&!editor.GetUnsavedScenes().Contains(path),"Saving a token edit establishes a clean scene checkpoint");
        await KeyUndo();
        check(graph.Beats[1].TextTokens.Count==0&&panel.Dirty&&editor.GetUnsavedScenes().Contains(path),"Undoing past the saved token keeps the older graph revision unsaved");
        await KeyUndo(redo:true);
        check(graph.Beats[1].TextTokens.Count==1&&!panel.Dirty&&!editor.GetUnsavedScenes().Contains(path),"Redo to the saved token clears both unsaved indications");
        await KeyUndo();panel.Save();await Frames();Clean("Saving the restored original establishes the original clean checkpoint again");

        var history=editor.GetEditorUndoRedo();
        history.CreateAction("Unrelated scene priority",customContext:scene);
        history.AddDoProperty(scene,Node.PropertyName.ProcessPriority,7);
        history.AddUndoProperty(scene,Node.PropertyName.ProcessPriority,0);history.CommitAction();
        await AddToken();await KeyUndo();
        check(GraphFingerprint.Of(graph)==initial&&!panel.Dirty&&scene.ProcessPriority==7&&editor.GetUnsavedScenes().Contains(path),
            "Undoing a token preserves unrelated scene changes and their unsaved indication");
        editor.SetMainScreenEditor("2D");await Frames();panel.NativeUndoMenu!.Undo();await Frames();
        check(scene.ProcessPriority==0&&!editor.GetUnsavedScenes().Contains(path),"The unrelated scene edit retains its native undo history");
        editor.SetMainScreenEditor("Story Graph");await Frames();

        var tabs=Nodes(tree.Root).OfType<TabBar>().First(tab=>Enumerable.Range(0,tab.TabCount).Any(i=>tab.GetTabTitle(i).Contains("StoryGraphSaveFixture",StringComparison.Ordinal)));
        int index=Enumerable.Range(0,tabs.TabCount).Single(i=>tabs.GetTabTitle(i).Contains("StoryGraphSaveFixture",StringComparison.Ordinal));
        tabs.EmitSignal(TabBar.SignalName.TabClosePressed,index);await Frames();
        check(!editor.GetOpenScenes().Contains(path)&&!panel.GetNode<ConfirmationDialog>("SwitchGraph").Visible&&
            !Nodes(tree.Root).OfType<ConfirmationDialog>().Any(dialog=>dialog.Visible&&dialog.GetOkButton().Text=="Save & Close"),
            "Closing the restored scene produces neither a native Save & Close prompt nor a StoryGraph save prompt");
    }

#endif
}
