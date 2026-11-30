# Activation frame budget

Seven fresh macOS Release processes per case on Apple M2 Pro, with Godot 4.7.2 Mono and a 60 FPS cap. Each case mounts the same three interactions with 64, 64, and 384 beats, then selects the largest after 45 process frames. The rendering control uses the same queued preparation and presents the same line directly through the dialogue view. Only the three activation cases start a runner. Each mode uses the same nine-frame observation window.

| Median across runs | Unprepared immediate | Prepared immediate | Prepared staged | Direct view |
| --- | ---: | ---: | ---: | ---: |
| Synchronous work at activation | 45.94 ms | 28.78 ms | 5.03 ms | 1.98 ms |
| Largest owner-thread activation slice | 45.94 ms | 28.78 ms | 6.27 ms | 1.98 ms |
| Longest frame in the nine-frame window | 54.66 ms | 39.50 ms | 20.76 ms | 17.28 ms |
| Frames above 16.67 ms in that window | 4 | 5 | 2 | 3 |
| Activation to first line | 45.44 ms | 28.33 ms | 115.12 ms | 1.98 ms |
| Activation to first draw | 54.51 ms | 39.41 ms | 124.85 ms | 12.71 ms |
| Process frames advanced before first draw | 0 | 0 | 8 | 0 |

The largest staged activation slice across all trials was 7.25 ms. The worst observed staged frame was 21.66 ms. The direct-view control peaked at 17.80 ms, so frame intervals around the cap also occur in the shared fixture. These intervals include engine work, rendering and pacing. The matched control establishes a reference for those costs. Subtracting the control's peak from the staged peak would compare different frames.

Staging separates preflight, live scene validation, binding, execution setup, and initial dialogue into owner-thread phases. Two structural validation passes remain, compared with four in the immediate case. For a fresh run whose first suspension is dialogue, the interpreter step, presentation preparation, and checkpoint commit are dispatched on separate owner frames. Dialogue delivery follows the commit, preserving recovery ordering. Restored starts and initial operation chains can still spend longer in a synchronous phase. Game callbacks, storage, and Godot engine work also contribute to the frame.

Prepared immediate activation spent a median 8.35 ms in the first durable segment, including 2.00 ms in checkpoint encoding and 1.02 ms in host persistence. The dialogue view took 1.72 ms. Phase measurements can be nested and should be interpreted individually. This fixture uses an in-memory host rather than disk I/O. The queue's 1 ms target is best effort. Staged trials had a median preparation peak of 4.30 ms. Scene entry and background preparation have their own timing fields in the raw results.

The remaining frame and response-time targets call for doing more work before input, including moving repeated structural checks and reusable setup into prepared artifacts. The live checks that depend on a particular scene and the durable commit ordering still need to be accounted for. Measure the next change against both the direct-view control and the prepared immediate case.

See the [raw summary](summary.json), the individual trial and environment JSON files, and the [reproduction command](../../../book/src/benchmarks.md#measure-scene-preparation).
