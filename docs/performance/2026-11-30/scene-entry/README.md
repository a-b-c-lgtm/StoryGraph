# Scene entry and background preparation

Seven fresh macOS Release processes per case on Apple M2 Pro with Godot 4.7.2 Mono and a 60 FPS cap. Each case loads the same three rooms with 64, 64, and 384 beats and the same dialogue view. The scene mounts on the frame after resource loading. The player walks for 45 process frames before activating the largest graph. The queue targets 1 ms and receives a priority hint after two walking frames.

## Scene load and mount

| Case | Load rooms | Load view asset | Mount scenes | Build dialogue views | Mount frame | Worst walking frame |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Preparation off | 22.51 ms | 4.47 ms | 16.43 ms | 9.92 ms | 24.72 ms | 42.54 ms |
| Automatic, step timing off | 23.15 ms | 4.68 ms | 17.08 ms | 9.55 ms | 27.84 ms | 36.66 ms |
| Automatic, step timing on | 22.20 ms | 4.50 ms | 17.61 ms | 10.13 ms | 28.43 ms | 37.08 ms |
| Automatic + loading warm-up | 12.20 ms | 0.00 ms | 3.37 ms | 0.91 ms | 16.68 ms | 30.08 ms |
| Automatic + warm-up + index reader probe | 11.82 ms | 0.00 ms | 3.29 ms | 0.99 ms | 14.53 ms | 28.50 ms |
| Targeted only | 21.88 ms | 4.55 ms | 16.19 ms | 9.26 ms | 25.96 ms | 36.22 ms |

Values are medians. Worst walking frame is the median of each trial's longest frame. Resource load and mount have separate frames. Mount time includes scene instantiation and the owner-thread work of joining the scene tree. The mount frame also includes the rest of the engine's frame and pacing.

Eager dialogue view creation cost 10.13 ms of the 17.61 ms cold mount with background preparation. With the queue off, the cost was close at 9.92 ms out of 16.43 ms. Running the existing loading warm-up reduced view creation to 0.91 ms and the whole mount to 3.37 ms. In that case the warm-up separately took 109.38 ms. The cold resource-load frame still needs its own budget. The warm-up uses the built-in dialogue scene in this fixture, so some benefit comes from warming that specific asset and its initialization code. Custom view scenes may incur their own costs.

## Preparation after mount

| Case | Peak queue frame | Slowest revision lookup step | Slowest graph copy step | Walking frames until graph ready |
| --- | ---: | ---: | ---: | ---: |
| Automatic, step timing off | 4.17 ms | — | — | 11 |
| Automatic, step timing on | 4.23 ms | 3.85 ms | 3.22 ms | 11 |
| Automatic + loading warm-up | 2.48 ms | 2.41 ms | 0.05 ms | 7 |
| Automatic + warm-up + index reader probe | 1.10 ms | 0.30 ms | 0.05 ms | 7 |
| Targeted only | 4.73 ms | 4.10 ms | 3.43 ms | 14 |

Peaks are medians of per-trial maxima. Per-step tracing is opt-in. The comparison with step timing off provides a check on its overhead. The phase label identifies the queue step that returned control. Its elapsed time can include transitions between adjacent iterator phases.

Cold baked revision lookup and graph copying were the largest individual steps. The existing warm-up brought the slowest graph-copy step to 0.05 ms, while the longest baked revision step still took 2.41 ms. The extra probe read and decoded a different room's baked index during loading. The probe took 2.55 ms, and the longest revision step during walking fell to 0.30 ms. That supports a first-use cost in the baked index path. The experiment does not separate JIT from other first-use native or file work. The queue's peak was 1.10 ms, still slightly above its 1 ms target.

The longest walking intervals also occurred with preparation off. When automatic preparation was enabled, the queue contributed a median of 1.01 ms to each trial's longest walking frame. Queue-step improvements therefore address a measured main-thread cost. Any remaining walking hitches still need a separate trace of Godot and the fixture. The run adds measurement only. Queue scheduling and scene lifecycle behavior are unchanged.

[Reproduction command](../../../book/src/benchmarks.md#profile-scene-entry-and-preparation-hitches) · [Raw summary](summary.json) · [Build and hardware](environment.json)
