#if TOOLS
using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;
using StoryGraphKit.Editor;
namespace StoryGraphSdkTests;

public static class PluginLifecycleRegression
{
    public static async Task Run(Node owner,Action<bool,string> check)
    {
        var dormant=new StoryGraphPlugin();
        using var unrelated=new Resource();
        try{
            dormant._MakeVisible(false);dormant._MakeVisible(true);
            check(!dormant._Handles(unrelated),"Visibility and selection callbacks are safe before plugin initialization");
            check(dormant._GetUnsavedStatus("")=="","An uninitialized plugin has no unsaved workspace");
            dormant._SaveExternalData();dormant._ExitTree();dormant._ExitTree();dormant._MakeVisible(false);
            check(true,"Uninitialized save/teardown callbacks are safe and teardown is idempotent");
        }finally{dormant.Free();}

        static T? Find<T>(Node root) where T:Node {if(root is T match)return match;foreach(var child in root.GetChildren())if(Find<T>(child) is {} found)return found;return null;}
        var editor=EditorInterface.Singleton;
        var plugin=Find<StoryGraphPlugin>(owner.GetTree().Root)??throw new Exception("Missing enabled Story Graph plugin.");
        var previous=editor.GetEditorMainScreen().GetChildren().OfType<StoryGraphPanel>().Single();
        // Disable while the three-frame framing continuation is pending.
        plugin._MakeVisible(true);editor.SetPluginEnabled("story_graph",false);
        for(int i=0;i<5;i++)await owner.ToSignal(owner.GetTree(),SceneTree.SignalName.ProcessFrame);
        plugin._MakeVisible(false);plugin._MakeVisible(true);plugin._SaveExternalData();plugin._ExitTree();
        check(plugin._GetUnsavedStatus("")==""&&!plugin._Handles(unrelated),"Late editor callbacks are safe after plugin shutdown");
        check(!GodotObject.IsInstanceValid(previous),"Disabling releases the old workspace while framing is pending");
        editor.SetPluginEnabled("story_graph",true);
        StoryGraphPanel? panel=null;
        for(int i=0;i<120&&panel==null;i++){await owner.ToSignal(owner.GetTree(),SceneTree.SignalName.ProcessFrame);panel=editor.GetEditorMainScreen().GetChildren().OfType<StoryGraphPanel>().FirstOrDefault(p=>!p.IsQueuedForDeletion());}
        check(panel!=null&&editor.GetEditorMainScreen().GetChildren().OfType<StoryGraphPanel>().Count()==1,"Re-enabling creates exactly one working workspace");
        var restored=Find<StoryGraphPlugin>(owner.GetTree().Root)??throw new Exception("Missing re-enabled plugin.");
        check(restored._GetPluginIcon() is { } icon&&icon.GetWidth()==32&&icon.GetHeight()==32,"The editor main-screen tab provides the StoryGraph vector icon");
        restored._MakeVisible(true);check(panel!.Visible,"The re-enabled workspace can be shown");restored._MakeVisible(false);check(!panel.Visible,"The re-enabled workspace can be hidden");
    }
}
#endif
