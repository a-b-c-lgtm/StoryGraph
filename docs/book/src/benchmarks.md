# Repeatable benchmarks

From the SDK checkout, install the current package into the sample, then run the benchmark driver on a quiet machine:

```sh
python3 tools/package.py install sample
python3 tools/benchmark.py run --godot /path/to/godot --output /tmp/story-before --repeats 5
python3 tools/benchmark.py run --godot /path/to/godot --output /tmp/story-after --repeats 5
python3 tools/benchmark.py compare /tmp/story-before /tmp/story-after --output /tmp/story-comparison.json
```

The driver builds Debug and uses a fresh process for each trial. It records SDK source hash, checkout, Godot, .NET, machine, and profiling mode. Raw JSON contains within-run medians, p95, managed allocation deltas, and post-teardown samples. The summary reports the median across process runs and the range of run medians. The file-store workload includes the sample store's synchronous writes. Use `--native` for an additional comparison with a rendered overlay. Use the same mode and fixture set before and after changing runtime code.

Investigate deterministic changes first, such as extra commits during idle or runners growing across cycles. Review timing spread before promoting a number to a CI limit. Compare pinned hardware and build settings for latency and allocation budgets. Keep correctness and clean shutdown tests as separate gates.

To measure [exported graph revision lookup](runtime.md#exported-graph-revisions) in an actual macOS Release export, install the matching Godot .NET export templates and run:

```sh
python3 tools/test_exported_revisions.py --godot /path/to/godot --output /tmp/story-exported-revisions
```

The driver verifies checkpoint compatibility in an isolated export, then alternates live hashing and baked lookup in fresh processes using the same 1,000-beat asset and in-memory store. It records start and restore latency and allocation. Those measurements begin after the authored resource is loaded. The driver drains retired test executions between samples, outside the measured intervals.

## Compare SQLite and whole-file persistence

The standalone sample in `sample/examples/sqlite/` demonstrates one checkpoint row per execution and an atomic fact patch. Run the same 16-quest workload with each backend:

```sh
python3 tools/benchmark_sqlite.py run --godot /path/to/godot --output /tmp/story-sqlite-comparison --repeats 5
```

Each batch performs 32 synchronous commits. Both backends receive the same checkpoints. The file backend rewrites the campaign document. SQLite updates the affected checkpoint row and changed facts in WAL mode with `synchronous=FULL`. The driver measures SDK checkpoint encoding, host serialization, and storage time separately. Use the JSON payload byte counts to compare how much data was serialized. SQLite transaction latency also includes SQL work and durability syncs.

To run the sample on its own, use `python3 tools/benchmark_sqlite.py prepare --output /tmp/story-sqlite-example` and follow `sample/examples/sqlite/README.md` to build and run the demo. The SQLite provider is restored only for the standalone example.
