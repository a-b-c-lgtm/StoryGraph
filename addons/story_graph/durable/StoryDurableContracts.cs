using System;
using System.Collections.Generic;
namespace StoryGraphKit;

public sealed record StoryInvocationContext(string OperationId,string ExecutionId,string ScopeId,StoryParticipantContext Participants);
public sealed record StoryVersionedFact(bool Value,long Version);
/// <summary>All calls are serialized by one host owner. Commit must atomically compare execution revision
/// and fact read versions, apply only Writes, and store the checkpoint. Throw on conflicts or save failure.
/// Provider effects in another store require an atomic effect/result ledger keyed by operation ID.</summary>
public interface IStoryDurableStore
{
    StoryVersionedFact Read(string scope,FactDefinition fact);
    void Commit(long expectedRevision,StoryDurableCheckpoint checkpoint,IReadOnlyDictionary<string,long> reads,IReadOnlyDictionary<string,bool> writes);
}
public enum StoryOperationStatus {Suspended,Completed,Failed}
public sealed record StoryOperationResult(StoryOperationStatus Status,string Descriptor="",string Result="",string Error="");
public sealed class StoryParticipantContext
{
    public string Initiator {get;set;}="";
    public string Group {get;set;}="";
    public string Policy {get;set;}="";
    public string PolicyRevision {get;set;}="";
    public string Data {get;set;}="";

    internal StoryParticipantContext Copy() => (StoryParticipantContext)MemberwiseClone();
}
public sealed class StoryDurableOperation
{
    public string Id {get;set;}="";
    public string Command {get;set;}="";
    public List<string> Arguments {get;set;}=new();
    public string Descriptor {get;set;}="";
    public StoryOperationStatus Status {get;set;}
    public string Result {get;set;}="";
    public string Error {get;set;}="";
    public string Clock {get;set;}="";
    public double Deadline {get;set;}

    internal StoryDurableOperation Copy()
    {
        var copy = (StoryDurableOperation)MemberwiseClone();
        copy.Arguments = Arguments == null ? null! : new(Arguments);
        return copy;
    }
}
public sealed record StoryDurableChoice(string Id,string Text,bool Available);
public sealed class StoryPresentationRequest
{
    public string Id {get;set;}="";
    public string Execution {get;set;}="";
    public string Scope {get;set;}="";
    public string Speaker {get;set;}="";
    public string Text {get;set;}="";
    public List<StoryDurableChoice> Choices {get;set;}=new();
    public StoryParticipantContext Context {get;set;}=new();
    public List<string> Audience {get;set;}=new();
    public List<string> RequiredParticipants {get;set;}=new();
    public List<string> ControlParticipants {get;set;}=new();
    public string PolicyState {get;set;}="";
    public bool Completed {get;set;}
    public string Choice {get;set;}="";

    internal StoryPresentationRequest Copy()
    {
        var copy = (StoryPresentationRequest)MemberwiseClone();
        copy.Context = Context?.Copy()!;
        copy.Choices = Choices == null ? null! : new(Choices);
        copy.Audience = Audience == null ? null! : new(Audience);
        copy.RequiredParticipants = RequiredParticipants == null ? null! : new(RequiredParticipants);
        copy.ControlParticipants = ControlParticipants == null ? null! : new(ControlParticipants);
        return copy;
    }
}
public sealed record StoryParticipantResponse(string Participant,string Choice="",string Data="");
public sealed record StoryPresentationDecision(bool Accepted,bool Completed,string Choice="",string PolicyState="");
/// <summary>The host authenticates responses and owns audience, eligibility, voting, roster changes,
/// subscriptions, and control locks. Reconcile must atomically check existing state and subscribe.
/// Repeated calls with the same operation ID return the stored result, including after a crash.</summary>
public interface IStoryDurableHost
{
    bool Supports(string command);
    object? Query(StoryCall call,StoryParticipantContext context);
    StoryOperationResult Reconcile(StoryDurableOperation operation,StoryParticipantContext context);
    string ClockDomain {get;}
    double Now(string clockDomain);
    void ConfigurePresentation(StoryPresentationRequest request);
    StoryPresentationDecision Respond(StoryPresentationRequest request,StoryParticipantResponse authenticatedResponse);
    void ReleasePresentation(string requestId);
    /// <summary>Idempotently release subscriptions on completion, detach, or explicit abandonment.</summary>
    void ReleaseOperation(StoryDurableOperation operation,bool abandoned){}
}
public sealed class StoryDurableCheckpoint
{
    public int Version {get;set;}=1;
    public string Execution {get;set;}="";
    public string Scope {get;set;}="";
    public long Revision {get;set;}
    public long Sequence {get;set;}
    public StoryParticipantContext Context {get;set;}=new();
    public StoryExecutionCheckpoint Interpreter {get;set;}=new();
    public StoryDurableOperation? Operation {get;set;}
    public StoryPresentationRequest? Presentation {get;set;}
    public string LastResult {get;set;}="";
    public bool Abandoned {get;set;}

    internal StoryDurableCheckpoint Copy() => CopyWithInterpreter(Interpreter?.Copy()!, Revision);

    // The interpreter state is freshly captured or already detached by the caller.
    internal StoryDurableCheckpoint CopyWithInterpreter(StoryExecutionCheckpoint interpreter, long revision)
    {
        var copy = (StoryDurableCheckpoint)MemberwiseClone();
        copy.Revision = revision;
        copy.Interpreter = interpreter;
        copy.Context = Context?.Copy()!;
        copy.Operation = Operation?.Copy();
        copy.Presentation = Presentation?.Copy();
        return copy;
    }
}
