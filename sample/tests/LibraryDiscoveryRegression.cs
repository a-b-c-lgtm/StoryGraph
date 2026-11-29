#if TOOLS
using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;
using StoryGraphKit;
using StoryGraphKit.Editor;
namespace StoryGraphSdkTests;
public static class LibraryDiscoveryRegression
{
    public static async Task Run(Node owner,Action<bool,string> check){
        const string folder="res://tests/library-discovery-generated";
        DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(folder));
        StoryGraph Graph(string title)=>new(){Title=title,Catalog=new(),Beats=new(){new(){Id="entry",Kind=StoryBeat.BeatKind.Entry},new(){Id="finish",Kind=StoryBeat.BeatKind.Finish}},Links=new(){new(){From="entry",To="finish"}}};
        void Save(Resource resource,string file){if(ResourceSaver.Save(resource,folder+"/"+file)!=Error.Ok)throw new Exception("Cannot save Library fixture: "+file);}
        Save(new CutsceneDefinition{Id="embedded",Graph=Graph("Embedded quest"),Outcomes=new[]{"done"}},"Wrapped.tres");
        var first=Graph("Dictionary graph");var second=Graph("Nested definition graph");
        Save(new LibraryContainer{Items={{"graph",first},{"alias",first},{"nested",new CutsceneDefinition{Graph=second}}}},"Container.tres");
        Save(new CutsceneDefinition{Graph=Graph("Binary quest")},"Binary.res");
        Save(new DerivedLibraryGraph{Title="Derived graph",Catalog=new()},"Derived.tres");
        Save(Graph("No class header"),"NoHeader.tres");
        string header=folder+"/NoHeader.tres";
        using(var file=FileAccess.Open(header,FileAccess.ModeFlags.Read)){string text=file.GetAsText().Replace("script_class=\"StoryGraph\"","");using var write=FileAccess.Open(header,FileAccess.ModeFlags.Write);write.StoreString(text);}
        var sceneRoot=new Node{Name="LibraryScene"};var trigger=new StoryTrigger{Name="Trigger",Definition=new(){Graph=Graph("Scene embedded quest")}};sceneRoot.AddChild(trigger);trigger.Owner=sceneRoot;
        var packed=new PackedScene();if(packed.Pack(sceneRoot)!=Error.Ok)throw new Exception("Cannot pack Library fixture.");Save(packed,"Embedded.tscn");sceneRoot.Free();
        var quoted = Graph("A graph with \"quotes\"");
        quoted.Beats[0].Text = "First line\n[sub_resource type=\"Resource\" id=\"fake\"]\nLast line";
        Save(quoted,"Quoted.tres");
        var textEntries = StoryGraphTextCatalog.Read(folder+"/Quoted.tres",
            path=>path=="res://addons/story_graph/core/StoryGraph.cs");
        check(textEntries is [var entry]&&entry.Title==quoted.Title&&entry.Path==folder+"/Quoted.tres",
            "Text discovery reads escaped titles and ignores section syntax inside authored strings");

        var assets=StoryGraphAssets.Find();
        check(!ResourceLoader.HasCached(folder+"/Wrapped.tres"),"Indexing an unopened graph does not add its owner to the shared cache");
        foreach(string title in new[]{"Embedded quest","Dictionary graph","Nested definition graph","Binary quest","Derived graph","No class header","Scene embedded quest"})
            check(assets.Count(asset=>asset.Title==title)==1,"Library discovers one graph: "+title);
        check(assets.Single(asset=>asset.Title=="Embedded quest").Path.Contains("Wrapped.tres::"),"Embedded Library entries keep their loadable subresource identity");
        check(assets.All(asset=>!asset.Path.Contains(".godot/")),"Library excludes engine cache directories");
        string scenePath=assets.Single(asset=>asset.Title=="Scene embedded quest").Path;
        check(StoryGraphAssets.Open(scenePath) is { Title: "Scene embedded quest" } selected&&selected.ResourcePath==scenePath,
            "An unopened scene subresource resolves through its owner without instantiating the scene");
        var panel=GD.Load<PackedScene>("res://addons/story_graph/StoryGraphPanel.tscn").Instantiate<StoryGraphPanel>();owner.AddChild(panel);
        var scene=GD.Load<PackedScene>("res://scenes/SignalHouse.tscn").Instantiate();owner.AddChild(scene);panel.UseScene(scene);
        var sceneGraphs=panel.SceneInvocations.Select(invocation=>invocation.Graph).Distinct().ToArray();
        panel.SetLibraryMode(true);var picker=panel.GetNode<OptionButton>("Margin/Rows/Navigation/Graphs");
        string[] Paths()=>Enumerable.Range(0,picker.ItemCount).Select(i=>picker.GetItemMetadata(i).AsString()).ToArray();
        check(sceneGraphs.All(graph=>graph!=null&&Paths().Contains(graph.ResourcePath)),"Browse all contains every graph listed for the current scene");
        var embedded=assets.Single(asset=>asset.Title=="Embedded quest");int index=Array.IndexOf(Paths(),embedded.Path);
        var authored=GD.Load<CutsceneDefinition>(folder+"/Wrapped.tres");
        picker.EmitSignal(OptionButton.SignalName.ItemSelected,(long)index);
        check(panel.Graph==authored.Graph&&panel.Graph?.Title=="Embedded quest"&&panel.Canvas.GetChildren().OfType<GraphNode>().Count()==2,"Selecting an embedded Library entry opens and renders that graph");
        var unsaved=Graph("Live unsaved quest");var live=new StoryTrigger{Definition=new(){Graph=unsaved}};scene.AddChild(live);
        panel.RefreshSceneContext();panel.SetLibraryMode(true);
        check(Enumerable.Range(0,picker.ItemCount).Any(i=>picker.GetItemText(i).Contains("Live unsaved quest")),"Library also includes live scene graphs without a saved resource path");
        Save(new CutsceneDefinition{Graph=Graph("Newly added quest")},"New.tres");panel.RefreshSceneContext(assets:true);
        check(Paths().Any(path=>path.Contains("New.tres::")),"Refreshing Library discovers newly added embedded graph assets");
        DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(folder+"/New.tres"));panel.RefreshSceneContext(assets:true);
        check(!Paths().Any(path=>path.Contains("New.tres::")),"Refreshing Library removes deleted graph assets");
        panel.QueueFree();scene.QueueFree();await owner.ToSignal(owner.GetTree(),SceneTree.SignalName.ProcessFrame);
        foreach(string file in DirAccess.GetFilesAt(folder))DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(folder+"/"+file));
        DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(folder));
    }
}
#endif
