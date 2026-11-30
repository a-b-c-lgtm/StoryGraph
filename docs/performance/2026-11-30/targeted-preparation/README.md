# Targeted interaction preparation

Seven fresh rendered Release trials per mode on Apple M2 Pro with Godot 4.7.2 Mono and a 60 FPS cap. Each trial mounts the same 64-, 64-, and 384-beat graphs and activates the largest after 45 process frames. The queue receives a scripted approach hint after two process frames and uses a 1 ms preparation budget. Both staged cases use the same activation path. The targeted-only case disables automatic registration. The [prior run](../frame-budget/README.md) used the same graph fixture and timing setup.

| Mode | Prior first draw | Current first draw | Process frames to draw | Longest frame in matched window | Scene preparation time | Graphs ready |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Unprepared immediate | 54.51 ms | 54.26 ms | 0 | 54.36 ms | 0.00 ms | 0 |
| Background, immediate | 39.41 ms | 40.38 ms | 0 | 40.47 ms | 23.20 ms | 3 |
| Background, staged | 124.85 ms | 125.51 ms | 8 | 20.63 ms | 23.88 ms | 3 |
| Targeted only, staged | — | 123.25 ms | 8 | 20.97 ms | 23.06 ms | 1 |
| Direct view | 12.71 ms | 13.13 ms | 0 | 17.65 ms | 24.02 ms | 3 |

All timings are medians across trials. Both staged modes reused prepared interaction data in every trial and crossed eight process-frame boundaries before drawing. Targeted-only preparation left two graphs untouched and produced a 2.26 ms difference in median first-draw latency versus background staging. The runs establish no meaningful improvement in first-draw latency or the longest frame. The large graph was selected in every trial. The fixture has no authored command-provider paths, so this comparison leaves the savings of pre-resolving a complex scene's provider paths unmeasured. The separate runtime regression checks a real 2D approach zone and a configured provider path.

Run the [scene preparation benchmark](../../../book/src/benchmarks.md#measure-scene-preparation) with `--repeats 7` to reproduce. The [raw summary](summary.json), per-trial results, and environment metadata are included.
