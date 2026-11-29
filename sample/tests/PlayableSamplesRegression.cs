using Godot;
using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using StoryGraphKit;
using SignalHouseSample;
using SignalHouseSample.Examples;
namespace StoryGraphSdkTests;

public static class PlayableSamplesRegression
{
    static System.Collections.Generic.IEnumerable<Node> Nodes(Node root){
        yield return root;foreach(var child in root.GetChildren())foreach(var node in Nodes(child))yield return node;
    }
    static async Task Capture(Node parent,string name){
        if(!OS.GetCmdlineUserArgs().Contains("--capture-playable")||DisplayServer.GetName()=="headless")return;
        await parent.ToSignal(parent.GetTree(),SceneTree.SignalName.ProcessFrame);RenderingServer.ForceDraw();
        using var image=parent.GetViewport().GetTexture().GetImage();image.SavePng("/tmp/storygraph-sample-"+name+".png");
    }
    public static async Task Run(Node parent,Action<bool,string> check){
        var menu=GD.Load<PackedScene>("res://scenes/Samples.tscn").Instantiate();parent.AddChild(menu);
        check(menu.GetChildren().SelectMany(node=>node.GetChildren()).OfType<Button>().Count()==3,"Sample launcher offers basic, durable and campaign examples");
        await Capture(parent,"menu");menu.QueueFree();await parent.ToSignal(parent.GetTree(),SceneTree.SignalName.ProcessFrame);
        foreach(string path in new[]{"res://content/Basic/Conversation.tres","res://content/Durable/Quest.tres"})
            check(GraphValidator.Errors(GD.Load<StoryGraph>(path)).Count==0,"Playable sample graph validates: "+path);
        var basic=GD.Load<PackedScene>("res://scenes/BasicDialogue.tscn").Instantiate<BasicDialogue>();parent.AddChild(basic);
        var conversation=basic.Talk();string first=basic.Session.DurableInfo.PresentationId;
        await Capture(parent,"basic");
        check(first.Length>0&&basic.ItemCount==0,"Basic sample starts with dialogue and no early reward");
        await basic.Session.Runner.Advance();
        check(basic.ItemCount==1&&basic.Session.Active,"Basic command grants its named reward before the final dialogue");
        string interrupted=basic.Session.DurableInfo.PresentationId;basic.Session.Cancel();
        check(!await conversation&&basic.ItemCount==1,"Basic cancellation preserves the completed game effect");
        conversation=basic.Talk();
        check(basic.Session.Execution!.Current.Id=="instructions"&&basic.Session.DurableInfo.PresentationId!=interrupted,"Basic replay starts at entry without a custom checkpoint store");
        await basic.Session.Runner.Advance();check(basic.ItemCount==1,"Basic idempotent inventory prevents duplicate rewards on replay");
        await basic.Session.Runner.Advance();check(await conversation,"Basic dialogue reaches its authored finish");
        basic.QueueFree();await parent.ToSignal(parent.GetTree(),SceneTree.SignalName.ProcessFrame);

        const string save="user://playable-quest-regression.json";
        string disk=ProjectSettings.GlobalizePath(save);if(System.IO.File.Exists(disk))System.IO.File.Delete(disk);
        DurableQuestDemo Load(){var scene=GD.Load<PackedScene>("res://scenes/DurableQuest.tscn").Instantiate<DurableQuestDemo>();scene.SavePath=save;parent.AddChild(scene);return scene;}
        var durable=Load();string request=durable.Host!.Runner.DurableInfo.PresentationId;
        check(durable.Host.Reply("connection-a",request),"Durable sample accepts its authenticated first participant");
        durable.Reload();
        await Capture(parent,"durable");
        await parent.ToSignal(parent.GetTree(),SceneTree.SignalName.ProcessFrame);
        await parent.ToSignal(parent.GetTree(),SceneTree.SignalName.ProcessFrame);
        check(Nodes(durable).OfType<Button>().All(button=>parent.GetViewport().GetVisibleRect().Encloses(button.GetGlobalRect())),"Durable sample acknowledgement and navigation controls fit the viewport "+parent.GetViewport().GetVisibleRect()+"; "+string.Join("; ",Nodes(durable).OfType<Button>().Where(button=>!parent.GetViewport().GetVisibleRect().Encloses(button.GetGlobalRect())).Select(button=>button.Text+": "+button.GetGlobalRect())));
        check(durable.Host!.Runner.DurableInfo.PresentationId==request&&!durable.Host.Reply("connection-a",request),"Durable reload retains request identity and the first player's acknowledgement");
        durable.Reply("connection-b");var oldWorld=durable.World;
        check(oldWorld.Subscriptions==1&&durable.Host.Runner.DurableInfo.OperationId.Length>0,"Durable sample waits on a retained offering signal");
        durable.Reload();check(oldWorld.Subscriptions==0&&durable.World.Subscriptions==1,"Reload releases the old subscription and recreates the pending wait");
        durable.World.PlaceOffering();durable.Host!.PumpCompletions();request=durable.Host.Runner.DurableInfo.PresentationId;
        check(durable.Store.Rewards==1&&durable.Store.RewardOperationCount==1&&request.Length>0,"Durable sample persists a reward receipt before showing its completion dialogue");
        durable.QueueFree();await parent.ToSignal(parent.GetTree(),SceneTree.SignalName.ProcessFrame);durable=Load();
        check(durable.Host!.Runner.DurableInfo.PresentationId==request&&durable.Store.Rewards==1,"Recreating the entire durable scene resumes its saved request without another reward");
        durable.Reply("connection-a");durable.Reply("connection-b");
        check(durable.Host!.Runner.DurableInfo.IsTerminal&&durable.Store.Saved!.Interpreter.State==StoryExecution.ExecutionState.Finished,"Both participants finish the persisted playable quest");
        durable.QueueFree();await parent.ToSignal(parent.GetTree(),SceneTree.SignalName.ProcessFrame);
        const string incompatible="{\"Version\":999}";System.IO.File.WriteAllText(disk,incompatible);durable=Load();
        check(durable.Host==null&&Nodes(durable).OfType<Label>().Any(label=>label.Text.Contains("Unsupported quest save version"))&&System.IO.File.ReadAllText(disk)==incompatible,"Durable sample reports incompatible saves without silently replacing their data");
        durable.QueueFree();await parent.ToSignal(parent.GetTree(),SceneTree.SignalName.ProcessFrame);System.IO.File.Delete(disk);
    }

    // Uses the same file store and graph as the playable sample in three fresh processes.
    sealed class InterruptedWorld : IReferenceQuestWorld
    {
        readonly DurableQuestWorld _world;public InterruptedWorld(DurableQuestWorld world)=>_world=world;
        public double CampaignTime=>_world.CampaignTime;
        public bool CheckAndSubscribe(string signal,string operation,Action completed,out IDisposable? subscription)=>_world.CheckAndSubscribe(signal,operation,completed,out subscription);
        public void ReleasePresentation(string request)=>_world.ReleasePresentation(request);
        public void GrantReward(string operation){_world.GrantReward(operation);throw new InvalidOperationException("Simulated process loss after reward persistence");}
    }
    public static bool ProcessStage(string[] args){
        int index=Array.IndexOf(args,"--sample-recovery");if(index<0)return false;
        string stage=args[index+1],path=args[index+2];
        void Check(bool ok,string text){if(!ok)throw new Exception(text);GD.Print("PASS · "+text);}
        if(stage=="write"){
            if(System.IO.File.Exists(path))System.IO.File.Delete(path);
            var store=new DurableQuestStore(path);var world=new DurableQuestWorld(store);var host=DurableQuestContent.Open(store,world,_=>{});
            string request=host.Runner.DurableInfo.PresentationId;host.Reply("connection-a",request);
            Check(store.Saved!.Presentation!.PolicyState.Contains("\"a\"")&&store.Rewards==0,"Playable quest persists a partial participant acknowledgement in the first process");host.Detach();
        }else if(stage=="effect"){
            var store=new DurableQuestStore(path);var world=new DurableQuestWorld(store);var host=DurableQuestContent.Open(store,new InterruptedWorld(world),_=>{});
            string request=host.Runner.DurableInfo.PresentationId;
            Check(!host.Reply("connection-a",request)&&host.Reply("connection-b",request),"Second process restores the first participant rather than counting them twice");
            world.PlaceOffering();bool interrupted=false;try{host.PumpCompletions();}catch(InvalidOperationException error){interrupted=error.Message.Contains("Simulated process loss");}
            Check(interrupted&&store.Rewards==1&&store.Saved!.Operation!.Command==ReferenceQuestHost.GrantReward,"Reward reaches disk while its operation still needs reconciliation");host.Detach();
        }else if(stage=="restore"){
            var store=new DurableQuestStore(path);var world=new DurableQuestWorld(store);var host=DurableQuestContent.Open(store,world,_=>{});
            string request=host.Runner.DurableInfo.PresentationId;
            Check(request.Length>0&&store.Rewards==1&&store.RewardOperationCount==1&&store.Saved!.Operation==null&&store.Read("sample.campaign",GD.Load<StoryGraph>("res://content/Durable/Quest.tres").Catalog.Facts[0]).Value,"Third process reconciles the saved reward exactly once and commits its fact with the continuation");
            host.Reply("connection-a",request);host.Detach();store=new(path);world=new(store);host=DurableQuestContent.Open(store,world,_=>{});
            Check(host.Runner.DurableInfo.PresentationId==request&&!host.Reply("connection-a",request)&&host.Reply("connection-b",request)&&host.Runner.DurableInfo.IsTerminal,"Recovered reward dialogue retains its request and partial acknowledgement through another reload");
            long revision=host.Runner.DurableInfo.Revision;host.Detach();store=new(path);host=DurableQuestContent.Open(store,new DurableQuestWorld(store),_=>{});
            Check(host.Runner.DurableInfo.IsTerminal&&host.Runner.DurableInfo.Revision==revision&&store.Rewards==1,"Completed quest reload performs no additional commit or reward");host.Detach();
        }else throw new InvalidOperationException("Unknown sample recovery stage: "+stage);
        return true;
    }
}
