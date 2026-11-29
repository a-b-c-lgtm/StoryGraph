# Build a game with StoryGraph

Build a two-scene game where a harbor keeper asks the player to repair a lighthouse. The campaign remembers its place across a restart. Each scene also has a conversation that can run while the campaign is waiting. Then capture the same trip with the overlay and file log and compare two ways to load story content.

Use Godot **4.7.2 .NET** and the **.NET 8 SDK**. The [walkthrough](tutorial.md) starts from an empty project. The [runtime guide](runtime.md) explains what the graph owns and what your game owns. The [profiling reference](profiling.md) describes the counters, logging API, and what can be measured on a headless server.

From an SDK checkout, open `sample/project.godot`, build the C# project, and choose **Harbor and Lighthouse**. For a shorter starting point, choose **Basic dialogue**. The **Durable quest** example adds a shared presentation policy for two participants.
