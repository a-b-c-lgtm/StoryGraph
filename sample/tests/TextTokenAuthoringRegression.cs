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
#endif
}
