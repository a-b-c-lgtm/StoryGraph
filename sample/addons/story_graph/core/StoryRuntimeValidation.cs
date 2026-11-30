using Godot;
using StoryGraphKit.Diagnostics;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

namespace StoryGraphKit;

internal static class StoryRuntimeValidation
{
    // Bump both when the exportable structural validation rules change.
    internal const string CommandFreeCertificate = "0";
    const string Rules = "StoryGraph structural validation 1";
    const string EnabledSetting = "story_graph/validation/use_exported_structure";
    static readonly ConditionalWeakTable<StoryGraph, Certificate> Certificates = new();
    static readonly Lazy<string> CommandContract = new(CommandFingerprint);

    sealed record Certificate(string Path, bool Valid);

    internal static List<string> Errors(StoryGraph graph)
    {
        if (!IsCertified(graph)) return GraphValidator.Errors(graph);
        using var timing = StoryProfiler.Measure("exported structural validation reuse", graph);
        return new();
    }

    internal static bool IsCertified(StoryGraph graph)
    {
        if (!StoryResourceCheckpointBindings.UsesDefaultExportedRevisions ||
            !ProjectSettings.GetSetting(EnabledSetting, true).AsBool())
            return false;
        string path = graph.ResourcePath;
        if (!StoryExportedRevisions.ValidPath(path) || graph.ResourceLocalToScene ||
            ResourceLoader.GetCachedRef(path) != graph)
            return false;
        if (Certificates.TryGetValue(graph, out var known))
        {
            if (known.Path == path) return known.Valid;
            Certificates.Remove(graph);
        }
        return Certificates.GetValue(graph, Read).Valid;
    }

    static Certificate Read(StoryGraph graph)
    {
        using var timing = StoryProfiler.Measure("exported structural validation lookup", graph);
        string? certificate = StoryExportedRevisions.FindEntry(graph, out _, out _)?.Validation;
        return new(graph.ResourcePath, certificate == CommandFreeCertificate ||
            certificate is { Length: 64 } && certificate == CommandContract.Value);
    }

#if TOOLS
    internal static string? Certify(StoryGraph graph)
    {
        var errors = GraphValidator.Errors(graph, internPaths: true);
        if (errors.Count != 0)
        {
            GD.PushWarning($"StoryGraph structural validation failed for {graph.ResourcePath}: {string.Join("; ", errors)}");
            return null;
        }

        bool commands = false;
        foreach (var member in StoryGraphCalls.Graphs(graph))
        {
            if (member.ResourceLocalToScene || !StoryExportedRevisions.ValidPath(member.ResourcePath)) return null;
            foreach (var call in StorySceneValidation.Calls(member))
            {
                commands = true;
                if (call.Arguments.Any(argument => argument?.Reference is IStoryArgumentValidation)) return null;
            }
        }
        return commands ? CommandContract.Value : CommandFreeCertificate;
    }
#endif

    static string CommandFingerprint()
    {
        var text = new StringBuilder(Rules);
        foreach (var (id, command) in StoryCommandRegistry.Commands.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            Add(id);
            Add(command.Provider.FullName);
            Add(command.Query.ToString());
            Add(command.Method.IsStatic.ToString());
            Add(command.Method.ContainsGenericParameters.ToString());
            AddType(command.Method.ReturnType);
            foreach (var parameter in command.AllParameters)
            {
                Add(parameter.Name);
                Add(parameter.IsOut.ToString());
                AddType(parameter.ParameterType);
            }
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));

        void Add(string? value) => text.Append('|').Append(value?.Length ?? 0).Append(':').Append(value);

        void AddType(Type type)
        {
            Add(type.FullName);
            if (!type.IsEnum) return;
            foreach (string name in Enum.GetNames(type))
            {
                Add(name);
                Add(Enum.Format(type, Enum.Parse(type, name), "D"));
            }
        }
    }
}
