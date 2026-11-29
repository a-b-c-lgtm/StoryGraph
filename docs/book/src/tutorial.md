# Harbor and Lighthouse

You will build a harbor and a lighthouse as separate scenes. The player takes a ferry, hears a repair instruction, fixes the beacon, returns, and receives one harbor token. Buttons stand in for movement and interaction so you can focus on StoryGraph integration. A campaign scene owns the current location and keeps the campaign runner alive as places change.

Create an empty Godot .NET project. Generate its C# project by creating a C# script in the editor. From the StoryGraph checkout, install the addon into the new project:

```sh
python3 tools/package.py install /path/to/harbor-project
```

Build C# in Godot or run `dotnet build` in the new project. Enable **Story Graph** under **Project → Project Settings → Plugins**. The chapters list matching files under `sample/` in the SDK checkout. Copy a referenced fixture and its dependencies or create equivalent resources from the Inspector. Use the sample's `content/Harbor/Facts.tres` as the shared fact catalog and `content/SignalHouse/Keeper.tres` with its portrait as the example character.

The completed project can also be assembled in a clean project without the other samples. Copy these paths from the sample, keeping their layout:

| Path under the sample | Contents |
| --- | --- |
| `content/Harbor/` and `content/SignalHouse/Keeper.*` | Authored graphs, a shared catalog, and the keeper |
| `scenes/HarborTutorial/` | Campaign shell, harbor scene, and lighthouse scene |
| `scripts/HarborCampaign.cs` and `scripts/HarborBackdrop.cs` | Scene and interaction wiring |
| `examples/ReferenceQuestHost.cs`, `DurableQuestStore.cs`, and `HarborWorld.cs` | Host adapter, tutorial save, and retained game events |

Set `scenes/HarborTutorial/Campaign.tscn` as the main scene. Remove the **Back to samples** button wiring when copying only this tutorial, or change it to return to your own menu. The Steps in the next chapters explain how each part is assembled.

Keep saves separate from your own game. The sample's reset button applies to the selected tutorial variant. When using both variants, use separate saves because their checkpoint graph revisions differ.
