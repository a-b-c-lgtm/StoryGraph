using Godot;
namespace SignalHouseSample;
public partial class Samples : Control
{
    public override void _Ready(){
        var rows=new VBoxContainer{Position=new(48,40),Size=new(900,580)};rows.AddThemeConstantOverride("separation",24);AddChild(rows);
        var title=new Label{Text="STORY GRAPH SAMPLES"};title.AddThemeFontSizeOverride("font_size",32);rows.AddChild(title);
        Add(rows,"Basic dialogue","Start here: a conversation and an idempotent reward. Interrupted dialogue restarts at its entry.","res://scenes/BasicDialogue.tscn");
        Add(rows,"Durable quest","A saved shared quest. Close and reopen to resume the same request, offering, and player acknowledgements.","res://scenes/DurableQuest.tscn");
        Add(rows,"Harbor and Lighthouse","Build and profile a two-scene campaign. Pass --direct to compare graph loading strategies.","res://scenes/HarborTutorial/Campaign.tscn");
    }
    void Add(VBoxContainer rows,string title,string description,string scene){
        rows.AddChild(new Label{Text=description,AutowrapMode=TextServer.AutowrapMode.WordSmart});
        var button=new Button{Text=title,CustomMinimumSize=new(0,60)};rows.AddChild(button);
        button.Pressed+=()=>GetTree().ChangeSceneToFile(scene);
    }
}
