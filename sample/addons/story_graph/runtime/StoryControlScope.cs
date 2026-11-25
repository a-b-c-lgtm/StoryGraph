using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
namespace StoryGraphKit;
/// <summary>A consumer exposes its existing control flag; the SDK never implements movement/AI.</summary>
public interface IStoryControlTarget {bool StoryControlsEnabled {get;set;}}
/// <summary>Optional dynamic target collection, for example actors loaded by a scene or party service.</summary>
public interface IStoryControlSource {IEnumerable<Node> StoryControlTargets {get;}}
/// <summary>Suspends controls for a story and restores their prior state on release/teardown.
/// Overlapping SDK scopes share leases, so one conversation cannot unlock another's targets.</summary>
[Tool,GlobalClass]
public partial class StoryControlScope : StorySessionComponent
{
    [Export] public Godot.Collections.Array<Node> Targets {get;set;}=new();
    [Export] public Godot.Collections.Array<Node> Sources {get;set;}=new();
    sealed class Lease {public int Count;public bool Before;}
    static readonly ConditionalWeakTable<Node,Lease> Leases=new();
    readonly HashSet<Node> _held=new(ReferenceEqualityComparer.Instance);
    protected override void ConnectSession(){Host.Presented+=Acquire;Host.ActionBeginning+=Release;Host.Released+=Release;}
    void Hold(Node node){if(!IsInstanceValid(node)||node is not IStoryControlTarget control||!_held.Add(node))return;var lease=Leases.GetOrCreateValue(node);if(lease.Count++==0){lease.Before=control.StoryControlsEnabled;control.StoryControlsEnabled=false;}}
    void Acquire(){Release();foreach(var target in Targets)Hold(target);foreach(var source in Sources){if(!IsInstanceValid(source))continue;if(source is not IStoryControlSource controls)throw new InvalidOperationException("Control sources must implement IStoryControlSource.");foreach(var target in controls.StoryControlTargets)Hold(target);}}
    void Release(){foreach(var node in _held)if(Leases.TryGetValue(node,out var lease)&&--lease.Count==0){if(IsInstanceValid(node)&&node is IStoryControlTarget control)control.StoryControlsEnabled=lease.Before;Leases.Remove(node);}_held.Clear();}
    protected override void DisconnectSession(){Host.Presented-=Acquire;Host.ActionBeginning-=Release;Host.Released-=Release;Release();}
}
