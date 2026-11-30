# Preparing dialogue views on approach

Seven fresh macOS Release processes per case on Apple M2 Pro with Godot 4.7.2 Mono at a 60 FPS cap. Every case mounts three rooms and assigns the same SDK dialogue scene. A targeted-only queue receives an approach hint on the third walking frame, and the player activates the 384-beat graph after 45 walking frames. Two graph-only cases give the hint directly to the graph queue and skip interaction-specific view preparation. The benchmark measures immediate activation with the graph snapshot ready in every case.

The experimental path defers only view creation. It prepares and binds the selected view before validating its interaction scene bindings. The view stays hidden until execution presents the first line. Untouched rooms retain no views. The eager path creates three views at mount. The benchmark checks view counts and instance reuse. The default SDK presentation lifecycle is unchanged.

## Scene entry and first draw

| Case | Scene mount | Mount frame | Worst walking frame | Draw after input | View created during activation |
| --- | ---: | ---: | ---: | ---: | ---: |
| Cold, eager | 16.53 ms | 25.84 ms | 17.63 ms | 37.67 ms | 0.00 ms |
| Cold, prepare view on approach | 7.28 ms | 16.45 ms | 20.00 ms | 39.94 ms | 0.00 ms |
| Warmed, eager | 2.83 ms | 11.11 ms | 17.60 ms | 16.48 ms | 0.00 ms |
| Warmed, prepare view on approach | 1.94 ms | 9.44 ms | 17.57 ms | 15.73 ms | 0.00 ms |
| Warmed, graph-only hint, eager view | 2.91 ms | 10.58 ms | 17.57 ms | 15.88 ms | 0.00 ms |
| Warmed, graph-only hint, view on activation | 1.93 ms | 9.65 ms | 17.60 ms | 15.84 ms | 0.74 ms |

Timings are medians. Mount time measures setup on the owner thread. Mount frame and walking frames also include engine work and pacing. First draw uses Godot's post-draw callback. Cold eager first-draw times ranged from 31.07–43.03 ms. Cold deferred ranged from 31.63–42.65 ms. Warm eager ranged from 14.64–17.63 ms and warm deferred from 11.12–17.39 ms.

## Frame that prepared the view

| Case | View preparation | Frame that created the view | Queue on the view frame | Peak queue frame |
| --- | ---: | ---: | ---: | ---: |
| Cold, prepare view on approach | 17.05 ms | 20.00 ms | 18.69 ms | 18.69 ms |
| Warmed, prepare view on approach | 0.74 ms | 16.68 ms | 1.30 ms | 2.92 ms |

Deferral removes the three eager views from scene mount. When the render path is cold, creating the first view on a walking frame causes a larger preparation spike. Loading warm-up brings the view creation itself below about 1 ms in this fixture. The existing warm-up stood separately at 100.58 ms in the warm deferred case.

An already prepared view adds no measured view instantiation to activation. If only the graph was prepared, the warm deferred path creates its view during activation and draws in 15.84 ms versus 15.88 ms for the equivalent eager case. These timings cover the built-in view and an in-memory host. Other assets and UI startup code may behave differently.

All measured trials ran in the process-local non-activating window mode. The macOS foreground monitor recorded 0 activations of the benchmark application during the measured batch. The monitor tracked application activation only.

[Reproduction command](../../../book/src/benchmarks.md#compare-eager-and-prepared-dialogue-views) · [Raw summary](summary.json) · [Build and hardware](environment.json)
