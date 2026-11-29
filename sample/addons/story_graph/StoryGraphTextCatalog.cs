using Godot;
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StoryGraphKit.Editor;

// Text resource declarations identify a graph by the script on its own
// [resource] or [sub_resource] section. Reading those declarations needs no
// Godot resource or dependency load. Unrecognized syntax uses the native loader.
internal static class StoryGraphTextCatalog
{
    const string Quoted = @"""(?:\\.|[^""\\])*""";
    static readonly Regex Section = new(@"^\[(?<name>[a-z_]+)(?: |\])", RegexOptions.CultureInvariant);
    static readonly Regex Attribute = new(@"\b(?<name>[a-z_]+)\s*=\s*(?<value>" + Quoted + ")", RegexOptions.CultureInvariant);
    static readonly Regex Script = new(@"^script\s*=\s*ExtResource\(\s*(?<id>" + Quoted + @")\s*\)$", RegexOptions.CultureInvariant);

    public static StoryGraphAsset[]? Read(string path, Func<string, bool> isGraphScript)
    {
        using var input = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        if (input == null) return null;
        var scripts = new Dictionary<string, string>(StringComparer.Ordinal);
        var assets = new List<StoryGraphAsset>();
        string? identity = null;
        string title = "New story";
        bool graph = false, quoted = false;
        void FinishSection()
        {
            if (graph && identity != null) assets.Add(new(identity, title));
            identity = null;
            graph = false;
            title = "New story";
        }

        var first = input.GetLine();
        if (!first.StartsWith("[gd_resource ", StringComparison.Ordinal) &&
            !first.StartsWith("[gd_scene", StringComparison.Ordinal)) return null;

        try
        {
            while (input.GetPosition() < input.GetLength())
            {
                string line = input.GetLine().Trim();
                if (line.Length == 0 || (!quoted && line.StartsWith(';'))) continue;
                bool wasQuoted = quoted;
                for (int i = 0; i < line.Length; i++)
                {
                    if (quoted && line[i] == '\\') i++;
                    else if (line[i] == '"') quoted = !quoted;
                }
                if (wasQuoted) continue;
                var section = Section.Match(line);
                if (section.Success)
                {
                    FinishSection();
                    var fields = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (Match attribute in Attribute.Matches(line))
                        fields[attribute.Groups["name"].Value] = JsonSerializer.Deserialize<string>(attribute.Groups["value"].Value)!;
                    switch (section.Groups["name"].Value)
                    {
                        case "ext_resource" when fields.GetValueOrDefault("type") == "Script":
                            if (!fields.TryGetValue("id", out string? id) || !fields.TryGetValue("path", out string? scriptPath))
                                return null;
                            scripts[id] = scriptPath;
                            break;
                        case "resource": identity = path; break;
                        case "sub_resource":
                            if (!fields.TryGetValue("id", out string? sub)) return null;
                            identity = path + "::" + sub;
                            break;
                    }
                    continue;
                }
                if (identity == null) continue;
                int equal = line.IndexOf('=');
                if (equal < 0) continue;
                string property = line[..equal].TrimEnd();
                if (property == "script")
                {
                    var value = Script.Match(line);
                    if (!value.Success) return null;
                    string external = JsonSerializer.Deserialize<string>(value.Groups["id"].Value)!;
                    if (!scripts.TryGetValue(external, out var scriptPath)) return null;
                    graph = isGraphScript(scriptPath);
                }
                else if (property == "Title")
                {
                    if (quoted) return null;
                    title = JsonSerializer.Deserialize<string>(line[(equal + 1)..]) ?? "";
                }
            }
            if (quoted) return null;
            FinishSection();
            return assets.ToArray();
        }
        catch (JsonException) { return null; }
    }
}
