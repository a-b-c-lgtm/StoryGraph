using Godot;
namespace StoryGraphKit;
/// <summary>Optional response template with an independently arranged label.</summary>
[Tool,GlobalClass]
public partial class StoryResponseButton : Button
{
    [Export] public Label? TextLabel {get;set;}
    public void Present(StoryResponse response){
        if(TextLabel!=null){Text="";TextLabel.Text=response.Text;}else Text=response.Text;
        Disabled=!response.IsAllowed;FocusMode=response.IsAllowed?FocusModeEnum.All:FocusModeEnum.None;
    }
}
