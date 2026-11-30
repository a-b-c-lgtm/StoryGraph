#if TOOLS
using Godot;
using System;
using System.Collections.Generic;

namespace StoryGraphKit.Editor;

[Tool]
internal partial class StoryRevisionExportPlugin : EditorExportPlugin
{
    readonly Dictionary<string, bool> _scripts = new(StringComparer.Ordinal);

    public override string _GetName() => "StoryGraphRevisions";

    public override void _ExportBegin(string[] features, bool isDebug, string path, uint flags) => _scripts.Clear();
    public override void _ExportEnd() => _scripts.Clear();

    public override void _ExportFile(string path, string type, string[] features)
    {
        if (path.GetExtension().ToLowerInvariant() is not ("tres" or "res" or "tscn" or "scn") ||
            !StoryGraphAssets.Candidate(path, _scripts))
            return;

        // Load from disk rather than the editor cache so the index covers the
        // same saved content as the export, including external dependencies.
        if (ResourceLoader.Load(path, cacheMode: ResourceLoader.CacheMode.IgnoreDeep) is not {} owner) return;

        var revisions = new Dictionary<string, StoryExportedRevisions.Entry>(StringComparer.Ordinal);
        StoryGraphAssets.Walk(owner, path, graph =>
        {
            if (graph.ResourcePath.Length == 0 || graph.ResourceLocalToScene) return false;
            try
            {
                string revision = StoryResourceCheckpointBindings.BakeRevision(graph);
                string? certificate = null;
                try { certificate = StoryRuntimeValidation.Certify(graph); }
                catch (Exception error)
                {
                    GD.PushWarning($"StoryGraph could not certify {graph.ResourcePath}: {error.Message}");
                }
                revisions.TryAdd(graph.ResourcePath, new(revision, certificate));
            }
            catch (InvalidOperationException error)
            {
                GD.PushWarning($"StoryGraph will compute the revision for {graph.ResourcePath} at runtime: {error.Message}");
            }
            return false;
        });
        if (revisions.Count != 0)
            AddFile(StoryExportedRevisions.IndexPath(path), StoryExportedRevisions.EncodeCertified(revisions), false);
    }
}
#endif
