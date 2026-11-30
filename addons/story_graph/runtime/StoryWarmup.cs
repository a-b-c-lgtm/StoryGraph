using Godot;
using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace StoryGraphKit;

/// <summary>Warms the built-in local dialogue startup path during a loading screen.</summary>
public static class StoryWarmup
{
    const string DialoguePath = "res://addons/story_graph/runtime/Dialogue.tscn";
    static readonly ConditionalWeakTable<SceneTree, Pending> Runs = new();

    sealed class Pending
    {
        internal Task? Work;
    }

    /// <summary>Call on the Godot owner thread and await before enabling player input.
    /// The probe uses a private viewport, graph, adapter, and in-memory state.</summary>
    public static Task PrepareAsync(SceneTree tree, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(tree);
        cancellation.ThrowIfCancellationRequested();
        var pending = Runs.GetOrCreateValue(tree);
        pending.Work ??= Prepare(tree, pending);
        return cancellation.CanBeCanceled ? pending.Work.WaitAsync(cancellation) : pending.Work;
    }

    static async Task Prepare(SceneTree tree, Pending pending)
    {
        SubViewport? viewport = null;
        try
        {
            // Loading scenes can request warm-up from _Ready, while the tree is locked.
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            viewport = new()
            {
                ProcessMode = Node.ProcessModeEnum.Always,
                GuiDisableInput = true,
                Disable3D = true,
                RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
            };
            var session = new StorySession { IsWarmup = true };
            if (ResourceLoader.Exists(DialoguePath)) session.ConversationScene = GD.Load<PackedScene>(DialoguePath);
            var queue = new StoryPreparationQueue { StageActivation = false, FrameBudgetMs = 8 };
            var graph = ProbeGraph();
            var trigger = new StoryTrigger
            {
                Session = session,
                Repeat = StoryTrigger.RepeatPolicy.EveryActivation,
                Definition = new() { Id = "storygraph-warmup", Graph = graph, Outcomes = new[] { "done" } },
            };
            viewport.AddChild(queue);
            viewport.AddChild(session);
            viewport.AddChild(trigger);
            tree.Root.AddChild(viewport);
            trigger.PrioritizePreparation();
            if (!await queue.PrepareForActivation(graph))
                throw new InvalidOperationException("StoryGraph warm-up could not prepare the probe.", queue.LastPreparationError);
            // Let the interaction's prepared providers and outcomes publish as well.
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            var run = trigger.Run();
            if (run.IsFaulted) await run;
            if (session.Runner.Line == null)
                throw new InvalidOperationException("StoryGraph warm-up did not reach its probe dialogue.");
            await session.Runner.Advance();
            if (!await run) throw new InvalidOperationException("StoryGraph warm-up did not complete.");
        }
        catch
        {
            pending.Work = null;
            throw;
        }
        finally
        {
            if (GodotObject.IsInstanceValid(viewport)) viewport!.QueueFree();
        }
    }

    static StoryGraph ProbeGraph()
    {
        var speaker = new CharacterDefinition { Id = "warmup", DisplayName = "Warm-up" };
        return new()
        {
            Title = "StoryGraph warm-up",
            Catalog = new(),
            Cast = new() { speaker },
            Beats = new()
            {
                new() { Id = "entry", Kind = StoryBeat.BeatKind.Entry },
                new() { Id = "line", Kind = StoryBeat.BeatKind.Dialogue, Character = speaker, Text = "Warm-up." },
                new() { Id = "finish", Kind = StoryBeat.BeatKind.Finish, Outcome = "done" },
            },
            Links = new() { new() { From = "entry", To = "line" }, new() { From = "line", To = "finish" } },
        };
    }
}
