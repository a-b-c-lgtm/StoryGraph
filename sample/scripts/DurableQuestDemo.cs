using Godot;
using System;
using System.IO;
using StoryGraphKit;
using SignalHouseSample.Examples;
namespace SignalHouseSample;

// Two local buttons stand in for server-authenticated player connections; no networking is simulated.
public partial class DurableQuestDemo : Control
{
    [Export] public string SavePath {get;set;}="user://durable-quest.json";
    public ReferenceQuestHost? Host {get;private set;}
    public DurableQuestStore Store {get;private set;}=null!;
    public DurableQuestWorld World {get;private set;}=null!;
    Label _status=null!,_line=null!,_party=null!;Button _a=null!,_b=null!,_offering=null!;
    string _request="";
    public override void _Ready(){
        var rows=new VBoxContainer{Position=new(36,28),Size=new(1080,640)};rows.AddThemeConstantOverride("separation",16);AddChild(rows);
        var title=new Label{Text="DURABLE QUEST"};title.AddThemeFontSizeOverride("font_size",32);rows.AddChild(title);
        rows.AddChild(new Label{Text="Two herders, one offering. Progress and acknowledgements survive closing the app."});
        _status=new(){AutowrapMode=TextServer.AutowrapMode.WordSmart};rows.AddChild(_status);
        _line=new(){AutowrapMode=TextServer.AutowrapMode.WordSmart,CustomMinimumSize=new(0,90)};rows.AddChild(_line);
        _party=new();rows.AddChild(_party);
        var participants=new HBoxContainer();rows.AddChild(participants);
        _a=Button(participants,"Player A: acknowledge",()=>Reply("connection-a"));
        _b=Button(participants,"Player B: acknowledge",()=>Reply("connection-b"));
        _offering=Button(rows,"Place the offering",()=>{World.PlaceOffering();Host!.PumpCompletions();});
        var navigation=new HBoxContainer();rows.AddChild(navigation);
        Button(navigation,"Reload from disk",Reload);
        Button(navigation,"Reset this sample's save",()=>{Close();File.Delete(ProjectSettings.GlobalizePath(SavePath));Reload();});
        Button(navigation,"Back to samples",()=>GetTree().ChangeSceneToFile("res://scenes/Samples.tscn"));
        _a.Disabled=_b.Disabled=_offering.Disabled=true;
        try{Reload();}catch(Exception error){_status.Text="Could not load the sample save: "+error.Message;}
    }
    Button Button(Container parent,string text,Action action){
        var button=new Button{Text=text,CustomMinimumSize=new(0,42),SizeFlagsHorizontal=SizeFlags.ExpandFill};parent.AddChild(button);
        button.Pressed+=()=>{try{action();}catch(Exception error){_status.Text="Could not continue: "+error.Message;}};return button;
    }
    public void Reload(){
        Close();Store=new(ProjectSettings.GlobalizePath(SavePath));World=new(Store);
        Host=DurableQuestContent.Open(Store,World,Present);
        Host.Runner.NotificationFailed+=NotificationFailed;
        // Initial publication occurs during Open, before Host is assigned. Initial sync is explicit.
        Host.PublishCurrent(force:true);
    }
    void NotificationFailed(Exception error)=>_status.Text="Presentation delivery failed: "+error.Message;
    public void Reply(string connection)=>Host!.Reply(connection,_request);
    void Present(ReferenceQuestUpdate update){
        _request=update.Presentation?.Id??"";
        _status.Text=$"Saved revision {update.Revision} · Rewards: {Store.Rewards} · "+(update.Finished?"Quest complete":"Quest in progress");
        _line.Text=update.Presentation?.Text??(update.Finished?"The shared quest is complete. Reload keeps the same single reward.":"Waiting for an offering. You can close and reopen the app here.");
        string policy=update.Presentation?.PolicyState??"";
        _party.Text=_request.Length==0?"No conversation is waiting.":$"Saved request: {_request}\nAcknowledgements: {(policy.Length==0?"none":policy)}";
        _a.Disabled=_request.Length==0||policy.Contains("\"a\"");_b.Disabled=_request.Length==0||policy.Contains("\"b\"");
        _offering.Disabled=update.Finished||_request.Length>0||Store.Offering;
    }
    void Close(){if(Host!=null){Host.Runner.NotificationFailed-=NotificationFailed;Host.Detach();Host=null;}}
    public override void _ExitTree()=>Close();
}
