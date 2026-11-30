# Scene preparation benchmark

Five fresh rendered macOS Release processes per case on Apple M2 Pro, using a 60 FPS cap. Each process loads the same 64-, 64-, and 384-beat graphs and mounts the same dialogue views. The prepared case gives the queue 1 ms per frame and prioritizes the large graph after two process frames. Both cases activate it after 45 frames. A small moving control keeps the window drawing while it waits. The fixture exercises StoryGraph and the render loop with a light background workload.

| Median elapsed time | Queue off | Queue on |
| --- | ---: | ---: |
| Mount the three interactions | 16.93 ms | 17.07 ms |
| Scene-entry frame | 33.42 ms | 36.84 ms |
| Worst frame between entry and activation | 31.77 ms | 33.87 ms |
| Worst frame around activation | 66.94 ms | 57.35 ms |
| Activation to first line | 58.38 ms | 46.00 ms |
| Activation to first draw | 66.84 ms | 57.24 ms |
| Execution preparation during activation | 13.05 ms | 2.74 ms |

The selected graph was ready and reused its snapshot in all five prepared trials. Five queue operations, including priority and activation requests, took a median 0.24 ms in total. Preparation across the three graphs took a median 21.20 ms in total. The largest observed slice was 4.49 ms against the 1 ms target. Cold calls and other indivisible steps can exceed that target. The game also pays for live validation and the first execution segment at activation. The fixture still exceeds a 16.67 ms frame budget.

In a separate three-process Release comparison per case, the player activated the graph after one frame. The selected graph was still preparing in every queued trial. Waiting for it lowered the median worst activation frame from 69.41 ms to 45.61 ms, while median time to first line rose from 59.19 ms to 168.57 ms. All prepared trials reused the completed snapshot. [Early activation results](early-activation/summary.json)

A separate headless Debug smoke run exercised activation before preparation finished. The runner reused the resulting snapshot. With live hashing and a 1 ms slice budget, the large graph took 9.6 seconds from activation to first line in that run. The packaged measurements above use the Release fixture and its baked revisions.

See the [raw summary](summary.json), the individual trials and environment metadata, and the [reproduction command](../../../book/src/benchmarks.md#measure-scene-preparation).
