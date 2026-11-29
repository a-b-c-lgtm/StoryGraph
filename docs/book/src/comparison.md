# 5. Compare loading strategies

Start the same scene with `-- --direct --profile-log --profile-overlay`. The default variant uses independently started location graphs. Use a new save in each variant and follow the same story. In the direct variant use **Continue campaign dialogue** for briefing and inspection. In the streamed variant use **Play campaign conversation** and advance the local dialogue.

| Point | What to compare |
| --- | --- |
| Campaign first waits | A direct campaign has three execution graph copies: the root and both children. The streamed campaign has one until you start a local sequence. |
| At the lighthouse | The streamed location holds its own session. A local execution can exist alongside the campaign. The direct campaign continues holding both children. |
| Back at the harbor | Look for old local executions after the next GC and sample. The campaign root remains until the shell releases its runner. |
| Ending | Both saves should show one token. Compare the costs of startup, independent starts, and checkpoint writes. The two variants deliberately use different handoff boundaries. |

Loaded authored counts may include the location's optional conversation and scene resources still referenced by Godot. The collector measures resources it has observed. Compare execution counts first for the clearest signal. A short sample cannot establish a memory leak. For retention, repeat the cycle and look for growth across comparable post-teardown samples.
