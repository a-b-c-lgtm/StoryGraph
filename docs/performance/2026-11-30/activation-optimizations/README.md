# Activation warm-up and export validation

Seven fresh rendered macOS Release processes per configuration on Apple M2 Pro using Godot 4.7.2 Mono at 60 FPS. This runs the same prepared 384-beat graph as the [activation breakdown](../activation-breakdown/README.md), then completes and restarts it three times in each process. All four modes use the same SDK build, the same in-memory host and baked graph revisions. They use immediate activation with a prepared graph. The warm-up fixture runs before mounting the measured scene. The structural scans and certificate uses are asserted by the fixture.

## First activation

| Mode | Main-thread activation | First draw | Activation frame | Loading warm-up |
| --- | ---: | ---: | ---: | ---: |
| Live structural validation | 31.89 ms | 40.91 ms | 41.27 ms | — |
| Warm-up only | 4.12 ms | 14.53 ms | 14.85 ms | 112.21 ms |
| Export certification only | 26.40 ms | 35.68 ms | 35.95 ms | — |
| Warm-up and certification | 2.81 ms | 13.39 ms | 13.71 ms | 107.64 ms |

All values are medians. Activation frame is the interval measured around activation through line delivery and first draw. The combined case cut synchronous activation by 91% relative to the same-build control. 7 of 7 combined first-activation frames met the 16.67 ms target. The longest recorded first-activation frame in that case was 14.07 ms. The longest frames in the matched nine-frame observation window had a median of 17.21 ms and a maximum of 17.49 ms, including frames after the dialogue first drew.

## Repeat activation on the main thread

| Mode | Repeat 1 | Repeat 2 | Repeat 3 |
| --- | ---: | ---: | ---: |
| Live structural validation | 3.96 ms | 21.31 ms | 4.24 ms |
| Warm-up only | 4.34 ms | 15.16 ms | 6.63 ms |
| Export certification only | 2.17 ms | 2.21 ms | 2.12 ms |
| Warm-up and certification | 2.00 ms | 2.28 ms | 1.28 ms |

Warm-up shifts the first-use compilation cost to loading. Live structural validation still produces a repeat spike in this fixture. Export certification removes the structural scans and the corresponding spike. A custom view, provider, or save implementation may add its own first-use cost. The benchmark uses no authored provider paths and no disk-backed checkpoint I/O. The fixed-frame waits on the optional staged activation path are unchanged.

[Reproduction command](../../../book/src/benchmarks.md#compare-loading-warm-up-and-exported-validation) · [Raw summary](summary.json) · [Build and hardware](environment.json)
