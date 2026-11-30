using Godot;
using System;

namespace StoryGraphKit;

/// <summary>Requests preparation when a body enters the parent Area2D or Area3D.</summary>
[Tool, GlobalClass]
public partial class StoryPreparationZone : Node
{
    [Export] public StoryTrigger? Trigger { get; set; }

    Area2D? _area2D;
    Area3D? _area3D;

    public override void _Ready()
    {
        if (Engine.IsEditorHint()) return;
        _area2D = GetParent() as Area2D;
        _area3D = GetParent() as Area3D;
        if (_area2D != null) _area2D.BodyEntered += OnBodyEntered2D;
        if (_area3D != null) _area3D.BodyEntered += OnBodyEntered3D;
    }

    void OnBodyEntered2D(Node2D body) => Prepare();
    void OnBodyEntered3D(Node3D body) => Prepare();

    void Prepare()
    {
        if (Trigger is {} trigger && IsInstanceValid(trigger) && trigger.IsInsideTree())
            trigger.PrioritizePreparation();
    }

    public override void _ExitTree()
    {
        if (_area2D != null) _area2D.BodyEntered -= OnBodyEntered2D;
        if (_area3D != null) _area3D.BodyEntered -= OnBodyEntered3D;
        _area2D = null;
        _area3D = null;
        RequestReady();
    }

    public override string[] _GetConfigurationWarnings() =>
        Trigger == null || GetParent() is not (Area2D or Area3D)
            ? new[] { "Assign a StoryTrigger and place this node under an Area2D or Area3D." }
            : Array.Empty<string>();
}
