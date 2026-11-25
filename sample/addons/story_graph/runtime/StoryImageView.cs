using Godot;
using System;
namespace StoryGraphKit;
/// <summary>Reusable illustration control. Games arrange/theme the assigned native controls.</summary>
[Tool,GlobalClass]
public partial class StoryImageView : Panel
{
    [Export] public TextureRect? Picture {get;set;}
    [Export] public Label? CaptionLabel {get;set;}
    [Export] public bool UppercaseCaption {get;set;}
    public void Present(StoryImageContent content){if(Picture==null||CaptionLabel==null)throw new InvalidOperationException("Assign Picture and CaptionLabel.");Picture.Texture=content.Texture;CaptionLabel.Text=UppercaseCaption?content.Caption.ToUpperInvariant():content.Caption;Show();}
    public override string[] _GetConfigurationWarnings()=>Picture==null||CaptionLabel==null?new[]{"Assign Picture and CaptionLabel to native controls in this view."}:Array.Empty<string>();
}
