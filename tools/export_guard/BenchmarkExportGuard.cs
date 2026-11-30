#if TOOLS
using Godot;
using System;

namespace StoryGraphSdkTests;

[Tool]
public partial class BenchmarkExportGuard : EditorPlugin
{
    PackGuard? _guard;

    public override void _EnterTree()
    {
        _guard = new();
        AddExportPlugin(_guard);
    }

    public override void _ExitTree()
    {
        if (_guard == null) return;
        RemoveExportPlugin(_guard);
        _guard.Dispose();
        _guard = null;
    }

    [Tool]
    sealed partial class PackGuard : EditorExportPlugin
    {
        const long Mebibyte = 1024L * 1024;
        const long AllocationThreshold = 16 * Mebibyte;
        // One export callback can load, bake, and convert a large graph before
        // the next file boundary, so it needs headroom beyond the batch target.
        const long SmallObjectBudget = 192 * Mebibyte;
        const long LargeObjectBudget = 128 * Mebibyte;
        long _allocatedAtStart;
        int _regions;
        bool _active;

        public override string _GetName() => "StoryGraphFixtureGuard";

        public override void _ExportBegin(string[] features, bool isDebug, string path, uint flags)
        {
            _regions = 0;
            BeginRegion();
        }

        public override void _ExportFile(string path, string type, string[] features)
        {
            if (_active && GC.GetTotalAllocatedBytes(precise: true) - _allocatedAtStart >= AllocationThreshold &&
                EndRegion())
                BeginRegion();
        }

        public override void _ExportEnd()
        {
            if (!_active || !EndRegion()) return;
            CollectFinalizers();
            GD.Print("STORYGRAPH FIXTURE EXPORT GC REGION COMPLETED (" + _regions + " regions)");
        }

        void BeginRegion()
        {
            // Godot can reacquire a resource while its managed wrapper is queued
            // for finalization (godotengine/godot #83762). Drain between batches,
            // while packing is paused in the exporter callback.
            CollectFinalizers();
            _active = GC.TryStartNoGCRegion(SmallObjectBudget + LargeObjectBudget, LargeObjectBudget,
                disallowFullBlockingGC: true);
            if (!_active)
            {
                GD.PushError("StoryGraph could not reserve the export fixture's GC region.");
                return;
            }
            _allocatedAtStart = GC.GetTotalAllocatedBytes(precise: true);
            _regions++;
        }

        bool EndRegion()
        {
            _active = false;
            try
            {
                GC.EndNoGCRegion();
                return true;
            }
            catch (InvalidOperationException error)
            {
                GD.PushError("StoryGraph fixture export GC region ended during packing: " + error.Message);
                return false;
            }
        }

        static void CollectFinalizers()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }
}
#endif
