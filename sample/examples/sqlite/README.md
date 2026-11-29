# Standalone SQLite quest saves

This example implements StoryGraph's `IStoryDurableStore` with Microsoft.Data.Sqlite. Each execution has one checkpoint row. A transaction checks the expected execution revision and fact read versions, applies the fact patch, and saves the checkpoint together. The runner waits for the transaction to commit before advancing. The example uses a local database in WAL mode with `synchronous=FULL`. See the [SQLite WAL documentation](https://sqlite.org/wal.html) and [Microsoft.Data.Sqlite transactions](https://learn.microsoft.com/en-us/dotnet/standard/data/sqlite/transactions).

The sample host also grants a coin. It writes the wallet change and the operation receipt in a single transaction. If the runner stops after the grant and before recording completion, a retry with the same operation ID returns the same result. Copy `SqliteQuestStore.cs` to adapt the checkpoint transaction to your game. Replace the wallet example with your game's effect and receipt transaction.

## Run the sample

Use Godot 4.7.2 .NET, the .NET SDK, and Python 3. The first build may need access to NuGet to restore the provider and SQLite native runtime. From the SDK checkout:

```sh
python3 tools/benchmark_sqlite.py prepare --output /tmp/storygraph-sqlite-example
cd /tmp/storygraph-sqlite-example
dotnet build SqliteCheckpoint.csproj
/path/to/godot --headless --editor --import --quit
/path/to/godot --headless -- /tmp/storygraph-sqlite-example/quest.db
/path/to/godot --headless -- /tmp/storygraph-sqlite-example/quest.db
```

Use a new database path on the first run. Both runs finish with one coin. The prepared project includes the addon and can be run independently of the SDK checkout. The normal sample and addon builds have no SQLite package dependency.

## Reproduce the benchmark

From the SDK checkout, run on a quiet machine with a writable local disk:

```sh
python3 tools/benchmark_sqlite.py run --godot /path/to/godot --output /tmp/storygraph-sqlite-results --repeats 5
```

The driver builds an isolated sample and verifies rollback and reward recovery across two processes before running the benchmark. It alternates backends across fresh Godot processes. Each 20-batch trial advances 16 quests together on the story owner. Each quest has 1,024 facts and eight nested calls. Both backends make 32 synchronous commits per batch.

The file baseline serializes and rewrites the full campaign document on every commit, including the unchanged world data. SQLite seeds that same world data once and saves only the current checkpoint row and changed facts. The driver reports StoryGraph encoding, host JSON serialization, and storage time separately. SQLite storage time includes transaction statements and commit. The file storage measure covers write, flush, and replacement. Payload bytes count JSON passed to the backend. SQLite page and WAL writes are outside that byte count.

Open `summary.json` for the median across process medians, p95, and run-to-run range. The output also contains per-batch JSON, engine logs, and Godot, .NET, and source metadata. Save I/O runs in the operating system’s temporary directory. Set `TMPDIR` on macOS or Linux to measure a different local volume.
