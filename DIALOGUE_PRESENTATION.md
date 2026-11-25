# Designing a conversation scene

Story Graph owns speaker presentation, text reveal, responses, keyboard/controller input and focus. A game's adapter supplies world rules and runtime appearance. Both the included sample and external session adapters use the same controls.

## Start with a complete conversation

Instance `addons/story_graph/runtime/Conversation.tscn`. It contains a StorySession, CanvasLayer, screen and default dialogue view. Assign a trigger/graph and the appropriate scene scope. Its PersistentState and optional PresentationContext can be supplied by your campaign host. The runtime CharacterContext accessor creates a private context lazily when none was assigned; inspecting/loading a scene does not allocate an exported context resource. A headless session can omit the view.

To change the appearance, create a scene inherited from `runtime/Dialogue.tscn`, or create your own Control/PanelContainer scene with the `StoryDialogueView` script. Arrange standard Godot controls and assign these fields in the Inspector:

| Field | Node |
| --- | --- |
| Speaker | Label; optional for anonymous dialogue |
| Portrait | TextureRect; optional for text-only layouts |
| TextArea | RichTextLabel |
| Responses | Any Container appropriate to the response layout |
| ResponsesScroll | Optional ScrollContainer wrapping Responses |
| ContinueButton | Button |
| ResponseScene | PackedScene whose root is Button or StoryResponseButton |

There are no required node names or paths. Moving the portrait or the labels preserves exported node references. Use native Theme resources, fonts, styles, containers, anchors and AnimationPlayers to design the scene. The default response template uses StoryResponseButton, which can write to an independently arranged TextLabel; a plain Button is also supported.

Assign your view PackedScene to **StorySession.ConversationScene** and choose ConversationParent when it should be placed under a particular screen/CanvasLayer. A pre-instanced view can instead be assigned through View. An explicit ConversationScene overrides the pre-instanced view on the next conversation run. The included sample's layout button demonstrates left/right portrait arrangements.

LettersPerSecond controls reveal speed; zero shows the text immediately. Continue completes reveal before advancing. Responses appear after reveal and unavailable responses cannot receive focus or be selected. Response buttons are reused across lines. After reveal completes, the view stops its process callback. Captions and optional scrolling/fit behavior are exported. FitBottomToContent is opt-in for bottom-anchored panels; it uses the authored bottom offset rather than a fixed screen margin.

## Defaults and dynamic portraits

Every authored CharacterDefinition should have a default DisplayName and Portrait. The graph canvas and sandbox rehearsal display those defaults. Graph validation reports missing portrait warnings so incomplete authoring is visible without blocking headless/anonymous tests.

Runtime overrides live in a **StoryCharacterContext**, not in CharacterDefinition:

```csharp
session.CharacterContext.SetOverride(character, displayName: chosenName,
    portrait: generatedPortrait);
// This deliberately hides the portrait, including the authored fallback:
session.CharacterContext.SetOverride(character, displayName: "???", hidePortrait: true);
session.CharacterContext.ClearOverride(character);
```

The view updates a displayed speaker immediately when the context changes, without restarting text or replacing the response selection. A different context continues to see the defaults. The character resources and graph editor preview remain unchanged.

A game may register an event-driven actor resolver:

```csharp
var binding = context.RegisterResolver(character, owner,
    () => new StorySpeakerPresentation(actorName, cachedPortrait));
// Notify after the actor's cached name/portrait changes:
context.Refresh(character);
// Release when the scene/adapter stops owning this binding:
binding.Dispose();
```

Resolution is: authored defaults, then the registered actor resolver, then explicit overrides. A resolver may deliberately return a null portrait to hide an unknown identity. An explicit HidePortrait likewise prevents fallback. Generate/cache artwork when appearance changes, not in the resolver or per dialogue frame. Conflicting character resources with the same ID and ambiguous resolver owners fail registration.

## Use an existing dialogue runner

Implement `IStoryDialogueController` and call `StoryDialogueView.Bind(controller)`. Send `StoryLine` values containing the canonical Speaker resource, text and StoryResponse entries. The view needs no knowledge of your interpreter, save system, inventory, actors or scene transitions. Mark a response line ContinuesDialogue when it extends a previously displayed question after an action; this preserves the speaker/portrait and avoids replaying typing.

The controller owns progression, response selection, cancellation and error recovery. `ShowError` uses the same authored controls. Call Unbind on teardown; the view also removes subscriptions when it leaves the tree. Scene-specific resolvers must be disposed so a shared context does not retain old scene actors.
