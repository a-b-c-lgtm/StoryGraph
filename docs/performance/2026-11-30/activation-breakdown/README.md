# Prepared immediate activation breakdown

This is the same three-room fixture as the [targeted preparation comparison](../targeted-preparation/README.md), activating the prepared 384-beat graph after 45 frames. The host uses in-memory persistence and the graph has no authored command-provider paths. Seven fresh Release processes per mode ran on Apple M2 Pro with Godot 4.7.2 Mono and a 60 FPS cap. Each process ran one cold activation followed by three repeats after the previous run completed.

The earlier benchmark measured 30.42 ms from trigger call to return. The new paired control reproduced it at 30.52 ms. The exclusive trace measured 29.72 ms. The detailed timer stops when the call returns and charges elapsed time to the innermost active phase. Each trial's phases sum to its full activation time within floating-point precision. The owner-thread wall times can include runtime pauses and compilation inside the measured calls.

## Where the first activation spent its time

The cold column uses the individual trace with the median activation total so the rows add up. The warm column reports per-group medians across the first and third repeats, which did not exhibit the structural-validation spike discussed below.

| Exclusive phase group | Median-total cold trace | Typical warm phase medians |
| --- | ---: | ---: |
| Graph, scene, and durable validation | 9.122 ms | 2.820 ms |
| Trigger, session, and runner orchestration | 5.663 ms | 0.173 ms |
| Durable runner, bindings, and snapshot setup | 4.306 ms | 0.568 ms |
| Interpreter entry and execution | 2.936 ms | 0.022 ms |
| First presentation request, checkpoint, and notification | 5.056 ms | 0.069 ms |
| Line delivery and view update | 2.631 ms | 0.054 ms |
| Benchmark call boundary | 0.002 ms | 0.002 ms |
| **Total wall time** | **29.717 ms** | **3.733 ms** |

In the cold trace, 4.808 ms of validation was spent inside the four structural passes, and only 0.096 ms was spent in the baked revision lookup. The interpreter pump took 0.333 ms, with 2.603 ms in the call into that first interpreter start before or after the pump. The first presentation, checkpoint, and notification group includes 1.663 ms for encoding and 0.859 ms for the in-memory host commit. The remaining 2.534 ms covers durable dispatch and checkpoint-save dispatch, building and copying the request, publishing committed state, and delivering durable notifications. The checkpoint load itself took 0.010 ms.

## Cold compilation and the repeat spike

A separate six-process diagnostic run collected .NET EventPipe JIT and GC events on the same fixture, with activation boundary events added in a disposable copy. The diagnostic session was stopped and flushed while the game was still alive. The analysis paired JIT-start and method-load events by thread and method ID, and took the union of their intervals on the activation thread. Measured compilation is already inside the phase timings above.

- The median cold activation window was **31.10 ms**, with **23.50 ms overlapping synchronous JIT compilation** on the activation thread. The median cold run compiled 382 methods. Among the slowest were `GraphValidator.LocalErrors` and the generated async methods for runner startup. The runtime probe adds overhead, so this is an estimate for the cold cost rather than a subtraction from the 29.72 ms trace.
- In the normal benchmark, the three repeat medians were **3.72 ms**, **11.39 ms**, and **4.22 ms**. On the second repeat, the median time inside structural validation alone was **10.01 ms**. The control with the trace disabled also showed the spike, at **11.48 ms**.
- All six diagnostic processes compiled `GraphValidator.LocalErrors` on the activation thread during that same repeat, at the `OptimizedTier1OSR` tier. This is .NET compiling an optimized version while the validation method is executing. Compilation took a median **6.05 ms** in that repeat. No measured activation window overlapped a managed GC suspension.

The biggest cold cost in this fixture is first-use .NET compilation across the startup path. Structural validation is the largest recurring phase and also contains the repeat-activation compilation spike. A change to either cost should be evaluated against both the first activation and each subsequent repeat.

[Reproduction command](../../../book/src/benchmarks.md#account-for-immediate-activation-time) · [Exclusive timings](summary.json) · [Auxiliary JIT event summary](jit-evidence.json)
