using Godot;
using System;
using System.Collections.Generic;
namespace StoryGraphKit;
/// <summary>Runtime appearance overrides never mutate or serialize into shared character definitions.</summary>
[Tool,GlobalClass]
public partial class StoryCharacterContext : Resource
{
    sealed record Override(string? Name,Texture2D? Portrait,bool HidePortrait);
    sealed record Provider(object Owner,Func<StorySpeakerPresentation?> Resolve);
    readonly Dictionary<string,CharacterDefinition> _definitions=new();
    readonly Dictionary<string,Override> _overrides=new();
    readonly Dictionary<string,Provider> _providers=new();
    public event Action<string>? PresentationChanged;
    void Register(CharacterDefinition definition){
        if(string.IsNullOrWhiteSpace(definition.Id))throw new InvalidOperationException("Character identity must not be empty.");
        if(_definitions.TryGetValue(definition.Id,out var known)&&known!=definition)throw new InvalidOperationException("Different character resources share identity: "+definition.Id);
        _definitions[definition.Id]=definition;
    }
    public void SetOverride(CharacterDefinition character,string? displayName=null,Texture2D? portrait=null,bool hidePortrait=false){
        Register(character);_overrides[character.Id]=new(displayName,portrait,hidePortrait);Refresh(character);
    }
    public void ClearOverride(CharacterDefinition character){Register(character);if(_overrides.Remove(character.Id))Refresh(character);}
    /// <summary>Bind an external actor/customization source once. Call Refresh when its appearance changes.</summary>
    public IDisposable RegisterResolver(CharacterDefinition character,object owner,Func<StorySpeakerPresentation?> resolve){
        Register(character);
        if(_providers.TryGetValue(character.Id,out var existing)&&!ReferenceEquals(existing.Owner,owner))throw new InvalidOperationException("Ambiguous character presentation provider: "+character.Id);
        var provider=new Provider(owner,resolve);_providers[character.Id]=provider;Refresh(character);
        return new Registration(()=>{if(_providers.TryGetValue(character.Id,out var current)&&ReferenceEquals(current,provider)){_providers.Remove(character.Id);Refresh(character);}});
    }
    public void Refresh(CharacterDefinition character){Register(character);PresentationChanged?.Invoke(character.Id);}
    public StorySpeakerPresentation Resolve(CharacterDefinition? character,string fallbackName=""){
        if(character==null)return new(fallbackName,null);
        Register(character);
        var baseline=_providers.TryGetValue(character.Id,out var provider)?provider.Resolve():null;
        string name=baseline?.Name??character.DisplayName;
        Texture2D? portrait=baseline!=null?baseline.Portrait:character.Portrait;
        if(_overrides.TryGetValue(character.Id,out var value)){name=value.Name??name;portrait=value.HidePortrait?null:value.Portrait??portrait;}
        return new(name,portrait);
    }
    sealed class Registration : IDisposable
    {
        Action? _dispose;public Registration(Action dispose)=>_dispose=dispose;
        public void Dispose(){var dispose=_dispose;_dispose=null;dispose?.Invoke();}
    }
}
