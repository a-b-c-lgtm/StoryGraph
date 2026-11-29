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
