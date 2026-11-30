using Godot;
using System.Collections.Generic;
namespace StoryGraphKit;
public static class StorySceneValidation
{
    public static IEnumerable<Node> Nodes(Node root){
        yield return root;var children=root.GetChildren();using var owned=(Godot.Collections.Array)children;
        foreach(var child in children)foreach(var node in Nodes(child))yield return node;
    }
    public static Node ScopeFor(Node session){Node root=session;while(root.Owner!=null)root=root.Owner;return root==session?session.GetParent()??session:root;}
    public static List<string> Errors(StoryGraph graph,Node scope,Node? session,IEnumerable<GodotObject>? providers=null)
    {
        var errors = HostIntegration(session).ValidateScene(graph, scope, session, providers);
        if (GraphValidator.Errors(graph).Count == 0) ValidateProviders(graph, scope, session, providers, errors);
        return errors;
    }

    internal static List<string> ErrorsAfterStructuralValidation(StoryGraph graph, Node scope,
        Node? session, IEnumerable<GodotObject> providers)
    {
        var errors = HostIntegration(session).ValidateScene(graph, scope, session, providers);
        ValidateProviders(graph, scope, session, providers, errors);
        return errors;
    }

    static readonly StoryHostIntegration DefaultIntegration = new();

    static StoryHostIntegration HostIntegration(Node? session) =>
        session is StorySession { IsWarmup: true } ? DefaultIntegration : StoryHostIntegration.Current;

    static void ValidateProviders(StoryGraph graph, Node scope, Node? session,
        IEnumerable<GodotObject>? providers, List<string> errors)
    {
        if (providers == null)
        {
            var explicitProviders = new List<GodotObject>();
            if (session is StorySession host)
                foreach (var path in host.CommandProviders)
                    if (host.GetNodeOrNull(path) is {} node) explicitProviders.Add(node);
            providers = explicitProviders;
        }
        foreach(var member in StoryGraphCalls.Graphs(graph))foreach(var call in Calls(member)){
            if(!StoryCommandRegistry.Commands.TryGetValue(call.CommandId,out var signature))continue;
            var seen=new HashSet<GodotObject>();foreach(var provider in providers)if(GodotObject.IsInstanceValid(provider)&&signature.Provider.IsInstanceOfType(provider)&&seen.Add(provider)&&provider is IStoryCommandAuthoring authoring)
                foreach(var error in authoring.ValidateStoryCall(call,scope))errors.Add(call.CommandId+": "+error);
        }
    }
    /// <summary>Editor-safe scene health report. Consumer nodes contribute through IStorySceneValidation.</summary>
    public static List<string> Health(Node root){
        var errors=new List<string>();
        foreach(var node in Nodes(root)){
            if(node is IStorySceneValidation consumer)foreach(var error in consumer.ValidateStoryScene(root))errors.Add(node.Name+": "+error);
            if(node is StoryTrigger trigger&&trigger.Condition!=null)errors.AddRange(trigger.Condition.Errors());
            if(node is StoryConditionVisibility visibility&&visibility.Condition!=null)errors.AddRange(visibility.Condition.Errors());
        }
        return errors;
    }
    public static IEnumerable<StoryCall> Calls(StoryGraph graph){
        IEnumerable<StoryCall> Queries(StoryPredicate? predicate){if(predicate==null)yield break;if(predicate.Call!=null)yield return predicate.Call;foreach(var child in predicate.Children)foreach(var call in Queries(child))yield return call;}
        foreach(var beat in graph.Beats){foreach(var action in beat.Actions)if(action.Call!=null)yield return action.Call;foreach(var token in beat.TextTokens)yield return token.Call;foreach(var query in Queries(beat.Predicate))yield return query;}
    }
}

/// <summary>Consumer-owned authoring checks; called read-only by scene health validation.</summary>
public interface IStorySceneValidation {IEnumerable<string> ValidateStoryScene(Node scope);}
