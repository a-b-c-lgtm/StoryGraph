using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SignalHouseSample.Examples;
using StoryGraphKit;
using StoryGraphKit.Diagnostics;

namespace SignalHouseSample;

public partial class HarborCampaign : Control
{
    public bool DirectReferences { get; set; }
    public string? SavePath { get; set; }
    public ReferenceQuestHost Host { get; private set; } = null!;
    public DurableQuestStore Store { get; private set; } = null!;
    HarborWorld _world = null!;
    StoryProfiler? _profiler;
    StoryProfileOverlay? _overlay;
    Node? _location;
    Label _description = null!, _dialogue = null!, _log = null!;
    Button _advance = null!, _talk = null!, _travel = null!, _repair = null!, _chapter = null!;
    StoryPresentationRequest? _request;
    bool _localBusy;
    string _file = "";

    public override void _Ready()
    {
        DirectReferences |= OS.GetCmdlineUserArgs().Contains("--direct");
        _file = SavePath ?? ProjectSettings.GlobalizePath(DirectReferences ? "user://harbor-direct.json" : "user://harbor-streamed.json");
        var box = new VBoxContainer { Position = new(36, 26), Size = new(692, 460) };
        box.AddThemeConstantOverride("separation", 10);
        AddChild(box);
        _description = new Label();
        _dialogue = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        box.AddChild(_description);
        box.AddChild(_dialogue);
        _advance = Button(box, "Continue campaign dialogue", () => Acknowledge());
        _chapter = Button(box, "Play campaign conversation", async () => await PlayLocal("Chapter"));
        _talk = Button(box, "Optional conversation", async () => await PlayLocal("Talk"));
        _travel = Button(box, "Take the ferry", Travel);
        _repair = Button(box, "Repair the beacon", Repair);
        Button(box, "Toggle profiling overlay (F8)", ToggleOverlay);
        Button(box, "Start or stop profile log", ToggleLog);
        Button(box, "Restart this tutorial save", Reset);
        Button(box, "Back to samples", () => GetTree().ChangeSceneToFile("res://scenes/Samples.tscn"));
        _log = new Label();
        box.AddChild(_log);
        if (OS.GetCmdlineUserArgs().Contains("--profile-log")) ToggleLog();
        Open();
        var timer = new Timer { WaitTime = 0.5, Autostart = true };
        timer.Timeout += () => {
            if (_profiler is not {} profiler) return;
            var sample = profiler.Sample();
            _overlay?.Display(sample);
        };
        AddChild(timer);
        if (OS.GetCmdlineUserArgs().Contains("--profile-overlay")) ToggleOverlay();
    }

    Button Button(VBoxContainer box, string title, Action pressed)
    {
        var button = new Button { Text = title };
        button.Pressed += pressed;
        box.AddChild(button);
        return button;
    }

    void Open()
    {
        Store = new(_file);
        _world = new(Store);
        LoadLocation();
        var graph = GD.Load<StoryGraph>(DirectReferences ? "res://content/Harbor/CampaignDirect.tres" : "res://content/Harbor/CampaignStreamed.tres");
        var saved = Store.Saved;
        Host = new(graph, new StoryResourceCheckpointBindings(), Store, _world, saved?.Execution ?? Guid.NewGuid().ToString("N"),
            "tutorial.campaign", new[] { "local" }, connection => connection == "local" ? "local" : null, Show);
        if (saved == null) Host.Start();
        else if (saved.Interpreter.State == StoryExecution.ExecutionState.Finished) Host.Runner.Restore(saved);
        else Host.RestoreAndResume(saved);
        Refresh();
    }

    void LoadLocation()
    {
        if (_location != null) { RemoveChild(_location); _location.QueueFree(); }
        var path = _world.Location == "Harbor" ? "res://scenes/HarborTutorial/Harbor.tscn" : "res://scenes/HarborTutorial/Lighthouse.tscn";
        _location = GD.Load<PackedScene>(path).Instantiate();
        AddChild(_location);
        _location.GetNode<HarborBackdrop>("Backdrop").ShowRepair(_world.Ready("repaired"));
    }

    void Show(ReferenceQuestUpdate update) { _request = update.Presentation; Refresh(); }
    // Buttons ask the game world which named event is pending. Beat IDs are internal to the graph.
    bool NeedsChapter => _world.Awaiting("briefing") || _world.Awaiting("inspection");
    public void Acknowledge() { if (_request is {} request) Host.Reply("local", request.Id); }

    public void Travel()
    {
        bool leaving = _world.Awaiting("arrived");
        if (_localBusy || !leaving && !_world.Awaiting("returned")) return;
        _world.Record(leaving ? "arrived" : "returned", leaving ? "Lighthouse" : "Harbor");
        LoadLocation();
        Host.PumpCompletions();
        Refresh();
    }

    public void Repair()
    {
        if (_localBusy || !_world.Awaiting("repaired")) return;
        _world.Record("repaired");
        _location!.GetNode<HarborBackdrop>("Backdrop").ShowRepair(true);
        Host.PumpCompletions();
        Refresh();
    }

    public async Task PlayLocal(string trigger)
    {
        if (_localBusy || trigger == "Chapter" && !NeedsChapter) return;
        string? signal = trigger == "Chapter" ? _world.PendingSignal : null;
        _localBusy = true;
        Refresh();
        try
        {
            if (await _location!.GetNode<StoryTrigger>(trigger).Run() && signal != null)
            {
                _world.Record(signal);
                Host.PumpCompletions();
            }
        }
        finally { _localBusy = false; if (IsInsideTree()) Refresh(); }
    }

    public StorySession LocalSession => _location!.GetNode<StorySession>("Session");

    void Refresh()
    {
        if (Host == null) return;
        _description.Text = $"{_world.Location.ToUpperInvariant()}   ·   {(DirectReferences ? "Direct references" : "On-demand scenes")}   ·   Harbor tokens: {Store.Rewards}";
        _dialogue.Text = _request?.Text ?? (_world.PendingSignal switch
        {
            "briefing" => "Speak to the keeper before you sail.",
            "arrived" => "Take the ferry to the lighthouse.",
            "inspection" => "Look at the beacon before trying to repair it.",
            "repaired" => "Repair the beacon when you're ready.",
            "returned" => "Take the ferry back to the harbor.",
            _ => Host.Runner.DurableInfo.IsTerminal ? "Campaign finished." : "Campaign is waiting."
        });
        _advance.Disabled = _request == null || _localBusy;
        _chapter.Disabled = !NeedsChapter || _localBusy;
        _talk.Disabled = _localBusy || _request != null;
        _travel.Disabled = _localBusy || !_world.Awaiting("arrived") && !_world.Awaiting("returned");
        _repair.Disabled = _localBusy || !_world.Awaiting("repaired");
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.F8 }) ToggleOverlay();
    }

    void ToggleOverlay()
    {
        if (_overlay != null) { _overlay.Visible = !_overlay.Visible; return; }
        _profiler ??= StoryProfiler.Start();
        _profiler.Track(Host.Runner);
        TrackLocation();
        _overlay = new StoryProfileOverlay { Profiler = _profiler, AutoSample = false };
        // Place the overlay clear of the interaction controls.
        _overlay.Offset = new(740, 302);
        AddChild(_overlay);
    }

    void TrackLocation()
    {
        if (LocalSession.Runner.DurableExecution is {} local)
            _profiler?.Track(local);
        foreach (var trigger in _location!.GetChildren().OfType<StoryTrigger>())
            if (trigger.Definition?.Graph is {} graph) _profiler?.ObserveGraph(graph);
    }

    void ToggleLog()
    {
        if (_profiler?.LogPath != null)
        {
            _profiler.Dispose();
            _profiler = _overlay == null ? null : StoryProfiler.Start();
            if (_overlay != null) _overlay.Profiler = _profiler;
            _log.Text = "Capture saved.";
        }
        else
        {
            _profiler?.Dispose();
            string path = "user://harbor-" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + ".jsonl";
            _profiler = StoryProfiler.Start("tutorial", path);
            if (_overlay != null) _overlay.Profiler = _profiler;
            _log.Text = ProjectSettings.GlobalizePath(path);
        }
        if (Host != null) { _profiler?.Track(Host.Runner); TrackLocation(); }
    }

    void Reset()
    {
        if (_localBusy) return;
        Host.Detach();
        File.Delete(_file);
        _request = null;
        Open();
    }

    public override void _ExitTree()
    {
        Host?.Detach();
        _profiler?.Dispose();
    }
}
