using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
namespace StoryGraphKit;
/// <summary>Scene-authored controls, independent of interpreter/session implementation and node paths.</summary>
[Tool,GlobalClass]
public partial class StoryDialogueView : Control
{
    [Export] public Label? Speaker {get;set;}
    [Export] public TextureRect? Portrait {get;set;}
    [Export] public RichTextLabel? TextArea {get;set;}
    [Export] public Container? Responses {get;set;}
    [Export] public ScrollContainer? ResponsesScroll {get;set;}
    [Export] public Button? ContinueButton {get;set;}
    [Export] public PackedScene? ResponseScene {get;set;}
    [Export(PropertyHint.Range,"0,200,1,or_greater")] public float LettersPerSecond {get;set;}=42;
    [Export] public bool FitBottomToContent {get;set;}
    [Export] public float MinimumHeight {get;set;}=160;
    [Export] public float MaximumResponseHeight {get;set;}=180;
    [Export] public float ResponseRowHeight {get;set;}
    [Export] public string ContinueCaption {get;set;}="CONTINUE";
    [Export] public string ErrorCaption {get;set;}="CANNOT CONTINUE";
    [Export] public string CloseCaption {get;set;}="CLOSE";
    readonly List<Button> _buttons=new();IStoryDialogueController? _controller;StoryCharacterContext? _boundContext;StoryLine? _line;
    int _responseCount;double _letters;bool _choicesFocused,_fitQueued,_error;
    public string SpokenText=>TextArea?.Text??"";
    public string SpeakerName=>Speaker?.Text??"";
    public bool Revealing=>TextArea!=null&&TextArea.VisibleCharacters>=0&&TextArea.VisibleCharacters<TextArea.GetTotalCharacterCount();
    Control? ResponsePanel=>ResponsesScroll??(Control?)Responses;
    public override void _Ready(){
        SetProcess(false);if(Engine.IsEditorHint())return;
        if(ContinueButton!=null)ContinueButton.Pressed+=ContinuePressed;
        VisibilityChanged+=VisibilityUpdated;Hide();
    }
    public void Bind(IStoryDialogueController controller){
        if(_boundContext!=null)_boundContext.PresentationChanged-=CharacterChanged;
        _controller=controller;_boundContext=controller.CharacterContext;_boundContext.PresentationChanged+=CharacterChanged;_line=null;_error=false;
    }
    public void Unbind(){if(_boundContext!=null)_boundContext.PresentationChanged-=CharacterChanged;_controller=null;_boundContext=null;_line=null;SetProcess(false);}
    void CharacterChanged(string id){if(_line?.Character==id&&!_error)RefreshSpeaker();}
    void RefreshSpeaker(){
        if(_line==null)return;
        var value=_controller?.ResolveSpeaker(_line)??new StorySpeakerPresentation(_line.Speaker?.DisplayName??_line.Character,_line.Speaker?.Portrait);
        if(Speaker!=null){Speaker.Text=value.Name;Speaker.Visible=value.Name.Length>0;}
        if(Portrait!=null){Portrait.Texture=value.Portrait;Portrait.Visible=value.Portrait!=null;}
        QueueFit();
    }
    public void Present(StoryLine line){
        if(TextArea==null||Responses==null||ContinueButton==null||ResponseScene==null)throw new InvalidOperationException(string.Join("\n",_GetConfigurationWarnings()));
        _line=line;_error=false;RefreshSpeaker();
        if(!line.ContinuesDialogue||TextArea!.Text!=line.Text)TextArea!.Text=line.Text;
        _letters=0;TextArea!.VisibleCharacters=line.ContinuesDialogue||LettersPerSecond<=0?-1:0;
        _responseCount=line.Responses.Count;_choicesFocused=false;bool allowed=false;
        for(int i=0;i<_responseCount;i++){
            if(i==_buttons.Count){int index=i;var button=ResponseScene!.Instantiate<Button>();button.Name="Response"+i;button.Pressed+=()=>_=Choose(index);Responses!.AddChild(button);_buttons.Add(button);}
            var response=line.Responses[i];var current=_buttons[i];allowed|=response.IsAllowed;
            if(current is StoryResponseButton styled)styled.Present(response);
            else {current.Text=response.Text;current.Disabled=!response.IsAllowed;current.FocusMode=response.IsAllowed?FocusModeEnum.All:FocusModeEnum.None;}
            current.Show();
        }
        if(_responseCount>0&&!allowed)throw new InvalidOperationException("Conversation has no available response.");
        for(int i=_responseCount;i<_buttons.Count;i++){_buttons[i].Hide();_buttons[i].FocusMode=FocusModeEnum.None;}
        ResponsePanel?.Hide();ContinueButton!.Text=ContinueCaption;ContinueButton.Visible=_responseCount==0;
        Show();if(ContinueButton.Visible)ContinueButton.GrabFocus();ShowChoices();QueueFit();UpdateProcessing();
    }
    void ContinuePressed()=>_=Advance();
    public async Task Advance(){
        if(_controller?.HasDialogueFailure==true){_controller.ClearDialogueFailure();return;}
        if(_controller==null||!Visible||!_controller.CanAdvanceDialogue)return;
        if(Revealing){TextArea!.VisibleCharacters=-1;ShowChoices();UpdateProcessing();return;}
        if(_responseCount>0){ShowChoices();return;}
        await _controller.AdvanceDialogue();
    }
    public Task<bool> Choose(int index)=>_controller!=null&&Visible&&!Revealing&&index>=0&&index<_responseCount&&!_buttons[index].Disabled&&_controller.CanAdvanceDialogue?_controller.SelectDialogueResponse(index):Task.FromResult(false);
    void ShowChoices(){
        if(_responseCount==0||Revealing)return;ResponsePanel?.Show();
        if(!_choicesFocused){for(int i=0;i<_responseCount;i++)if(!_buttons[i].Disabled){_buttons[i].GrabFocus();break;}_choicesFocused=true;QueueFit();}
    }
    void QueueFit(){if(_fitQueued||!IsInsideTree()||Engine.IsEditorHint())return;_fitQueued=true;Callable.From(Fit).CallDeferred();}
    void Fit(){
        _fitQueued=false;if(!GodotObject.IsInstanceValid(this)||!IsInsideTree())return;
        if(ResponsesScroll!=null){float height=ResponseRowHeight>0?_responseCount*ResponseRowHeight:Responses?.GetCombinedMinimumSize().Y??0;ResponsesScroll.CustomMinimumSize=new(ResponsesScroll.CustomMinimumSize.X,Math.Min(MaximumResponseHeight,height));}
        if(FitBottomToContent)OffsetTop=OffsetBottom-Math.Max(MinimumHeight,GetCombinedMinimumSize().Y);
    }
    void VisibilityUpdated()=>UpdateProcessing();
    void UpdateProcessing()=>SetProcess(!Engine.IsEditorHint()&&Visible&&Revealing);
    public override void _Process(double delta){if(!Visible||!Revealing){SetProcess(false);return;}_letters+=delta*LettersPerSecond;TextArea!.VisibleCharacters=(int)_letters;if(!Revealing){ShowChoices();UpdateProcessing();}}
    public void ShowError(string message){
        _error=true;_line=null;_responseCount=0;
        if(Speaker!=null){Speaker.Show();Speaker.Text=ErrorCaption;}Portrait?.Hide();
        if(TextArea!=null){TextArea.Text=message;TextArea.VisibleCharacters=-1;}ResponsePanel?.Hide();
        if(ContinueButton!=null){ContinueButton.Text=CloseCaption;ContinueButton.Show();}Show();ContinueButton?.GrabFocus();QueueFit();SetProcess(false);
    }
    public override void _UnhandledInput(InputEvent input){
        if(!Visible||_controller==null||input.IsEcho())return;
        if(input.IsActionPressed("ui_accept")){GetViewport().SetInputAsHandled();_=Advance();}
        else if(input.IsActionPressed("ui_cancel")){GetViewport().SetInputAsHandled();if(_controller.HasDialogueFailure)_controller.ClearDialogueFailure();else _controller.CancelDialogue();}
    }
    public override string[] _GetConfigurationWarnings(){
        var warnings=new List<string>();if(TextArea==null)warnings.Add("Assign the dialogue RichTextLabel.");if(Responses==null)warnings.Add("Assign the response container.");if(ContinueButton==null)warnings.Add("Assign the continue Button.");if(ResponseScene==null)warnings.Add("Assign a response Button scene.");return warnings.ToArray();
    }
    public override void _ExitTree(){
        Unbind();if(Engine.IsEditorHint())return;
        // Scene teardown may already have disconnected native signals.
        if(GodotObject.IsInstanceValid(ContinueButton)&&ContinueButton!.IsConnected(BaseButton.SignalName.Pressed,Callable.From(ContinuePressed)))ContinueButton.Pressed-=ContinuePressed;
        if(IsConnected(CanvasItem.SignalName.VisibilityChanged,Callable.From(VisibilityUpdated)))VisibilityChanged-=VisibilityUpdated;
    }
}
