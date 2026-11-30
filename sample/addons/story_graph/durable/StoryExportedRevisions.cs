using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace StoryGraphKit;

internal static class StoryExportedRevisions
{
    const string Format = "STORYGRAPH-REVISIONS\t";
    const string Header = Format + "1";
    const string CertifiedHeader = Format + "2";
    internal readonly record struct Entry(string Revision, string? Validation);

    // This directory version identifies the revision algorithm. Header versions
    // identify the index encoding and do not change saved revision hashes.
    internal static string IndexPath(string resourcePath)
    {
        int embedded = resourcePath.IndexOf("::", StringComparison.Ordinal);
        string owner = embedded < 0 ? resourcePath : resourcePath[..embedded];
        return "res://addons/story_graph/.revisions-v" + StoryResourceCheckpointBindings.RevisionAlgorithm + "/" +
            owner["res://".Length..] + ".idx";
    }

    internal static byte[] Encode(IReadOnlyDictionary<string, string> revisions)
    {
        var text = new StringBuilder().Append(Header).Append('\n');
        foreach (var (path, revision) in revisions.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            text.Append(revision).Append('\t').Append(Escape(path)).Append('\n');
        }
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    internal static byte[] EncodeCertified(IReadOnlyDictionary<string, Entry> revisions)
    {
        var text = new StringBuilder().Append(CertifiedHeader).Append('\n');
        foreach (var (path, entry) in revisions.OrderBy(item => item.Key, StringComparer.Ordinal))
            text.Append(entry.Revision).Append('\t').Append(entry.Validation ?? "-").Append('\t')
                .Append(Escape(path)).Append('\n');
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    static string Escape(string path) => path.Replace("\\", "\\\\").Replace("\t", "\\t")
        .Replace("\r", "\\r").Replace("\n", "\\n");

    internal static string? Find(StoryGraph graph) => Find(graph, out _, out _);

    internal static string? Find(StoryGraph graph, out string? index, out StoryRevisionLookupStatus status) =>
        FindEntry(graph, out index, out status)?.Revision;

    internal static Entry? FindEntry(StoryGraph graph, out string? index, out StoryRevisionLookupStatus status)
    {
        index = null;
        string path = graph.ResourcePath;
        if (!ValidPath(path) || graph.ResourceLocalToScene)
        {
            status = StoryRevisionLookupStatus.IneligibleResource;
            return null;
        }

        index = IndexPath(path);
        if (!FileAccess.FileExists(index))
        {
            status = StoryRevisionLookupStatus.IndexMissing;
            return null;
        }
        if (ResourceLoader.GetCachedRef(path) != graph)
        {
            status = StoryRevisionLookupStatus.DetachedResource;
            return null;
        }

        return DecodeEntry(FileAccess.GetFileAsString(index), path, out status);
    }

    internal static bool ValidPath(string path) =>
        path.Length > "res://".Length && path.StartsWith("res://", StringComparison.Ordinal);

    internal static string? Decode(string text, string path, out StoryRevisionLookupStatus status) =>
        DecodeEntry(text, path, out status)?.Revision;

    internal static Entry? DecodeEntry(string text, string path, out StoryRevisionLookupStatus status)
    {
        status = StoryRevisionLookupStatus.MalformedIndex;
        var remaining = text.AsSpan();
        var header = ReadLine(ref remaining);
        bool certifiedFormat = header.SequenceEqual(CertifiedHeader);
        if (!certifiedFormat && !header.SequenceEqual(Header))
        {
            if (header.StartsWith(Format, StringComparison.Ordinal) && header.Length > Format.Length)
                status = StoryRevisionLookupStatus.UnsupportedFormat;
            return null;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        Entry? result = null;
        while (!remaining.IsEmpty)
        {
            var line = ReadLine(ref remaining);
            if (line.Length <= 65 || line[64] != '\t') return null;
            var hash = line[..64];
            foreach (char c in hash)
                if (!Uri.IsHexDigit(c)) return null;

            var body = line[65..];
            string? validation = null;
            if (certifiedFormat)
            {
                int separator = body.IndexOf('\t');
                if (separator < 1) return null;
                var certificate = body[..separator];
                if (!certificate.SequenceEqual("-"))
                {
                    if (certificate.Length is not (1 or 64)) return null;
                    foreach (char c in certificate)
                        if (!Uri.IsHexDigit(c)) return null;
                    validation = certificate.ToString();
                }
                body = body[(separator + 1)..];
            }
            string? entry = Unescape(body);
            if (entry == null || !ValidPath(entry) || !seen.Add(entry)) return null;
            if (string.Equals(entry, path, StringComparison.Ordinal)) result = new(hash.ToString(), validation);
        }

        status = result == null ? StoryRevisionLookupStatus.EntryMissing : StoryRevisionLookupStatus.Baked;
        return result;
    }

    static ReadOnlySpan<char> ReadLine(ref ReadOnlySpan<char> remaining)
    {
        int end = remaining.IndexOf('\n');
        var line = end < 0 ? remaining : remaining[..end];
        remaining = end < 0 ? default : remaining[(end + 1)..];
        return line;
    }

    static string? Unescape(ReadOnlySpan<char> path)
    {
        if (path.IndexOfAny('\t', '\r', '\0') >= 0) return null;
        if (!path.Contains('\\')) return path.ToString();

        var text = new StringBuilder(path.Length);
        for (int i = 0; i < path.Length; i++)
        {
            char c = path[i];
            if (c == '\\')
            {
                if (++i == path.Length) return null;
                c = path[i] switch { '\\' => '\\', 't' => '\t', 'r' => '\r', 'n' => '\n', _ => '\0' };
                if (c == '\0') return null;
            }
            text.Append(c);
        }
        return text.ToString();
    }
}
