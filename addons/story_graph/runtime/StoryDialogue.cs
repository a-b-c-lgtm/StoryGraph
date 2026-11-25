using Godot;
using System.Collections.Generic;
using System.Threading.Tasks;
namespace StoryGraphKit;
/// <summary>Presentation-only data; hosts keep transactions, world actions and persistence.</summary>
public sealed class StoryLine
{
    public string Id {get;set;}="";
    public string Character {get;set;}="";
    public CharacterDefinition? Speaker {get;set;}
    public string Text {get;set;}="";
    public bool ContinuesDialogue {get;set;}
    public List<StoryResponse> Responses {get;}=new();
}
public sealed class StoryResponse
{
    public string Text {get;set;}="";
    public bool IsAllowed {get;set;}=true;
}
public sealed record StorySpeakerPresentation(string Name,Texture2D? Portrait);
public interface IStoryDialogueController
{
    StoryCharacterContext CharacterContext {get;}
    bool CanAdvanceDialogue {get;}
    bool HasDialogueFailure {get;}
    StorySpeakerPresentation ResolveSpeaker(StoryLine line);
    Task AdvanceDialogue();
    Task<bool> SelectDialogueResponse(int index);
    bool CancelDialogue();
    void ClearDialogueFailure();
}
