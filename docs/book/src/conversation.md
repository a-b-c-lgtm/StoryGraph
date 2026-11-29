# 1. Build a harbor conversation

1. Create a **Node** root named `Harbor` and save it as `scenes/HarborTutorial/Harbor.tscn`. Instance `addons/story_graph/runtime/Conversation.tscn` as a child named `Session`.
2. In StoryGraph, create a graph and save it as `content/Harbor/HarborTalk.tres`. Assign the shared fact catalog and add the keeper to **Cast**. Connect **Entry → Dialogue → Finish** and set the finish outcome to `done`. The line is “The tide is turning. The ferry will run until sunset.”
3. Add a **StoryTrigger** named `Talk`. Create a **CutsceneDefinition** in its Definition field. Set its ID to `tutorial.harbor.talk`, set **Graph** to the authored graph and list `done` in **Outcomes**. Set **Session** to the scene's Session and **Repeat** to **Every Activation**.
4. Connect a button's **Pressed** signal to a method that awaits `Talk.Run()`. You can temporarily enable **On Scene Ready** to test without a button. Leave it off when wiring the final interaction.
5. Open StoryGraph with Harbor selected and choose **Scene → Browse current scene**. Select Harbor conversation, confirm the caller is the trigger, then rehearse it in the **Playthrough** panel.

For the temporary button, attach a C# script to Harbor, connect **Pressed** to `OnTalkPressed`, and use this handler:

```csharp
public async void OnTalkPressed()
{
    await GetNode<StoryGraphKit.StoryTrigger>("Talk").Run();
}
```

Run the scene, start the conversation, advance it, and start it again. It begins at Entry each time. A trigger references the whole definition because the graph owns routing, inputs, and outcomes. If another interaction needs part of this dialogue, extract those beats into an independently valid small graph.

Compare your result against `sample/scenes/HarborTutorial/Harbor.tscn` and `sample/content/Harbor/HarborTalk.tres`. The completed Harbor scene also has a Chapter trigger, introduced in the next chapter.
