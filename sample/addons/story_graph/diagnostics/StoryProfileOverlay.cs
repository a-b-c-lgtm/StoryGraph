using Godot;
using System;
using System.Linq;

namespace StoryGraphKit.Diagnostics;

/// <summary>Optional display for a capture. Toggle visibility independently of recording.</summary>
public partial class StoryProfileOverlay : CanvasLayer
{
    public bool AutoSample { get; set; } = true;
    public StoryProfiler? Profiler { get; set; }
    PanelContainer _panel = null!;
    Label _label = null!;
    Timer _timer = null!;

    public override void _Ready()
    {
        Layer = 100;
        _panel = new PanelContainer { Position = new(12, 12), MouseFilter = Control.MouseFilterEnum.Ignore };
        _label = new Label { MouseFilter = Control.MouseFilterEnum.Ignore };
        _label.AddThemeFontSizeOverride("font_size", 15);
        _panel.AddChild(_label);
        AddChild(_panel);
        if (!AutoSample) return;
        _timer = new Timer { WaitTime = 0.5, Autostart = true };
        _timer.Timeout += Refresh;
        AddChild(_timer);
        Refresh();
    }

    public void Refresh()
    {
        if (Profiler == null) return;
        Display(Profiler.Sample());
    }

    /// <summary>Use the same sample as an existing host-owned sampling timer.</summary>
    public void Display(StoryProfileSnapshot snapshot)
    {
        if (!Visible || _label == null) return;
        string timings = string.Join("\n", snapshot.Timings.OrderBy(x => x.Key)
            .Select(x => $"{x.Key}: {x.Value.LatestMs:F2} ms last  /  {x.Value.PeakMs:F2} peak ({x.Value.Count})"));
        _label.Text = $"StoryGraph  ·  frame {snapshot.FrameMs:F1} ms\n"
            + $"Tracked graphs {snapshot.AuthoredGraphs}  ·  copies {snapshot.ExecutionCopies}\n"
            + $"Running {snapshot.Executing}  ·  dialogue {snapshot.WaitingForPresentation}  ·  operation {snapshot.WaitingForOperation}\n"
            + $"Ready {snapshot.Ready}  ·  terminal retained {snapshot.TerminalRetained}  ·  dropped {snapshot.DroppedRecords}\n"
            + timings + (snapshot.LogError is {} error ? "\nLog: " + error : "");
    }
}
