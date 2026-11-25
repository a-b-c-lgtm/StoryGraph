using System;
namespace StoryGraphKit;

public enum StoryDurableChangeKind {Committed,Restored}
/// <summary>Immutable metadata from the last successfully persisted or validated restored checkpoint.
/// Reading this value never serializes a checkpoint. Local faults/detachment do not alter durable state.</summary>
public readonly record struct StoryDurableInfo(
    string ExecutionId,string ScopeId,long Revision,StoryExecution.ExecutionState State,
    string PresentationId,bool PresentationCompleted,string OperationId,string CommandId,
    StoryOperationStatus? OperationStatus,string Clock,double? Deadline,bool Abandoned)
{
    public bool HasCheckpoint=>Revision>0;
    public bool IsTerminal=>Abandoned||State==StoryExecution.ExecutionState.Finished;
}
public readonly record struct StoryDurableChange(StoryDurableInfo Info,StoryDurableChangeKind Kind);
