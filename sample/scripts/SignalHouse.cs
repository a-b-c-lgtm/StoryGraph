using Godot;
using StoryGraphKit;
namespace SignalHouseSample;
public partial class SignalHouse : Node2D,IStoryControlTarget,IStorySpeakerSource
{
    bool IStoryControlTarget.StoryControlsEnabled {get=>!Talk!.Disabled&&!ChangeLayout!.Disabled;set{Talk!.Disabled=!value;ChangeLayout!.Disabled=!value;}}
    public event System.Action? SpeakerPresentationChanged;
    public bool HasSpeaker(CharacterDefinition character)=>character.ResourcePath=="res://content/SignalHouse/Keeper.tres";
    public StorySpeakerPresentation ResolveSpeaker(CharacterDefinition character)=>new(_customAppearance?"Keeper Mira":character.DisplayName,_customAppearance?_generatedPortrait:character.Portrait);
    [Export] public StorySession? Session {get;set;}
    [Export] public StoryTrigger? Conversation {get;set;}
    [Export] public Button? Talk {get;set;}
    [Export] public Button? ChangeLayout {get;set;}
    [Export] public Button? ChangeAppearance {get;set;}
    [Export] public PackedScene? CompactView {get;set;}
    [Export] public PackedScene? DefaultView {get;set;}
    Texture2D? _generatedPortrait;bool _compact,_customAppearance;
    void ToggleLayout(){_compact=!_compact;Session!.ConversationScene=_compact?CompactView:DefaultView;ChangeLayout!.Text=_compact?"Portrait layout: right":"Portrait layout: left";}
    void ToggleAppearance(){
        var keeper=GD.Load<CharacterDefinition>("res://content/SignalHouse/Keeper.tres");_customAppearance=!_customAppearance;
        if(_customAppearance){
            if(_generatedPortrait==null){using var image=keeper.Portrait!.GetImage();
                for(int y=0;y<image.GetHeight();y++)for(int x=0;x<image.GetWidth();x++){var c=image.GetPixel(x,y);if(c.R>.6f&&c.B<.6f)image.SetPixel(x,y,new(c.B,c.R,c.G,c.A));}
                _generatedPortrait=ImageTexture.CreateFromImage(image);
            }
        }
        SpeakerPresentationChanged?.Invoke();
        ChangeAppearance!.Text=_customAppearance?"Appearance: customized":"Appearance: default";
    }
    [Export] public Label? Status {get;set;}
    public override void _Ready(){
        if(Engine.IsEditorHint())return;
        ChangeLayout!.Pressed+=ToggleLayout;ChangeAppearance!.Pressed+=ToggleAppearance;
        Talk!.Pressed+=Start;Session!.Began+=Began;Session.Finished+=Finished;Session.Cancelled+=Cancelled;Session.Failed+=Failed;
        Status!.Text="The beacon is dark. Speak with the keeper.";
    }
    async void Start(){try{await Conversation!.Run();}catch(System.Exception e){Failed(e.Message);}}
    void Began(){Status!.Text="Conversation in progress · choose a response below.";}
    void Finished(string outcome){Status!.Text=Session!.State.Facts.Count>0?"Beacon lit. Talk again to see the return-visit branch.":"The beacon remains dark. You can try again.";}
    void Cancelled(){Status!.Text="Conversation cancelled; previously committed facts remain.";}
    void Failed(string message){Status!.Text=message;}
    public override void _ExitTree(){if(Session==null)return;Session.Began-=Began;Session.Finished-=Finished;Session.Cancelled-=Cancelled;Session.Failed-=Failed;}
}
