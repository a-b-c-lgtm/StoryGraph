using Godot;
using System;
using System.Collections.Generic;
using System.Text.Json;

namespace StoryGraphKit;

internal static class StoryExportedRevisions
{
    // Bump this directory version if the default revision algorithm changes.
    internal static string IndexPath(string resourcePath)
    {
        int embedded = resourcePath.IndexOf("::", StringComparison.Ordinal);
        string owner = embedded < 0 ? resourcePath : resourcePath[..embedded];
        return "res://addons/story_graph/.revisions-v1/" + owner["res://".Length..] + ".json";
    }

    internal static string? Find(StoryGraph graph)
    {
        string path = graph.ResourcePath;
        if (!path.StartsWith("res://", StringComparison.Ordinal) || graph.ResourceLocalToScene)
            return null;

        string index = IndexPath(path);
        if (!FileAccess.FileExists(index) || ResourceLoader.GetCachedRef(path) != graph)
            return null;

        try
        {
            var revisions = JsonSerializer.Deserialize<Dictionary<string, string>>(FileAccess.GetFileAsString(index));
            string? revision = revisions?.GetValueOrDefault(path);
            return revision is { Length: 64 } && Array.TrueForAll(revision.ToCharArray(), Uri.IsHexDigit)
                ? revision
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
