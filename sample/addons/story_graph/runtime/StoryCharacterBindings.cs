using Godot;
using System;
using System.Collections.Generic;
namespace StoryGraphKit;
/// <summary>Consumer-owned dynamic names/portraits. Notify when their values change; sources may
/// represent scene actors, remote speakers or customization data without exposing game types.</summary>
public interface IStorySpeakerSource
{
    bool HasSpeaker(CharacterDefinition character);
    StorySpeakerPresentation ResolveSpeaker(CharacterDefinition character);
    event Action? SpeakerPresentationChanged;
}
/// <summary>Registers graph cast presentation, forwards change events and disposes registrations.
/// Empty Sources uses character resource defaults. No character controls, identity rules or art generation.</summary>
[Tool,GlobalClass]
public partial class StoryCharacterBindings : StorySessionComponent
{
    [Export] public Godot.Collections.Array<Node> Sources {get;set;}=new();
    readonly List<IDisposable> _registrations=new();readonly Dictionary<string,CharacterDefinition> _characters=new();
    protected override void ConnectSession(){foreach(var node in Sources){if(node is not IStorySpeakerSource source)throw new InvalidOperationException("Speaker sources must implement IStorySpeakerSource.");source.SpeakerPresentationChanged+=Refresh;}Host.Began+=Bind;}
    void Clear(){foreach(var registration in _registrations)registration.Dispose();_registrations.Clear();_characters.Clear();}
    void Bind(){
        Clear();if(Host.Runner.Definition?.Graph is not {} root)return;
        foreach(var graph in StoryGraphCalls.Graphs(root))foreach(var character in graph.Cast){
            if(_characters.TryGetValue(character.Id,out var existing)){if(existing!=character)throw new InvalidOperationException("Ambiguous canonical character: "+character.Id);continue;}_characters.Add(character.Id,character);
            IStorySpeakerSource? selected=null;
            foreach(var node in Sources)if(node is IStorySpeakerSource source&&source.HasSpeaker(character)){if(selected!=null&&!ReferenceEquals(selected,source))throw new InvalidOperationException("Ambiguous speaker source: "+character.Id);selected=source;}
            if(selected!=null){var source=selected;var definition=character;_registrations.Add(Host.CharacterContext.RegisterResolver(character,this,()=>source.ResolveSpeaker(definition)));}
        }
    }
    void Refresh(){foreach(var character in _characters.Values)Host.CharacterContext.Refresh(character);}
    public string DisplayName(string id)=>_characters.TryGetValue(id,out var character)?Host.CharacterContext.Resolve(character).Name:id;
    [StoryCallable("Characters.Name",true,Help="Resolve a character's current display name through the session presentation context.")]
    public string GetDisplayName(CharacterDefinition character)=>Host.CharacterContext.Resolve(character).Name;
    protected override void DisconnectSession(){Host.Began-=Bind;foreach(var node in Sources)if(node is IStorySpeakerSource source)source.SpeakerPresentationChanged-=Refresh;Clear();}
}
