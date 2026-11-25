using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using StoryGraphKit;
namespace SignalHouseSample;

// The complete basic integration: a session, a graph, and a game command provider.
public partial class BasicDialogue : Control
{
    [Export] public StorySession Session {get;set;}=null!;
    [Export] public CutsceneDefinition Conversation {get;set;}=null!;
    [Export] public Button TalkButton {get;set;}=null!;
    [Export] public Label InventoryLabel {get;set;}=null!;
    // Replace with your game's inventory/save service. This example deliberately has no disk save.
    readonly HashSet<string> _inventory=new();
    public int ItemCount=>_inventory.Count;
    public override void _Ready(){
        TalkButton.Pressed+=OnTalk;
        GetNode<Button>("Layout/Cancel").Pressed+=()=>Session.Cancel();
        GetNode<Button>("Layout/Back").Pressed+=()=>GetTree().ChangeSceneToFile("res://scenes/Samples.tscn");
    }
    async void OnTalk(){try{await Talk();}catch(Exception error){InventoryLabel.Text=error.Message;}}
    public async Task<bool> Talk(){
        TalkButton.Disabled=true;
        try{return await Session.Run(Conversation);}
        finally{if(GodotObject.IsInstanceValid(TalkButton))TalkButton.Disabled=false;}
    }
    [StoryCallable("Basic.CollectKeepsake",Help="Idempotently grant this visit's named keepsake.")]
    public void CollectKeepsake(){
        _inventory.Add("keeper.keepsake");
        InventoryLabel.Text=$"Keepsakes: {ItemCount}. Replaying this dialogue cannot add a second copy.";
    }
}
