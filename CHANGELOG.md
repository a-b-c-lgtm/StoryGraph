# Changelog

## Unreleased

- Keep native scene history in sync with document-owned Inspector edits, so undoing a text-token addition clears the scene save prompt while preserving unrelated scene edits and save checkpoints.

- Fix native Inspector text-token creation and undo/redo by preserving empty token slots and unassigned queries in graph snapshots. Cover incomplete-token copying, persistence, and actual Inspector edits.

- Add interleaved command/query dispatch benchmarks, checked direct-call controls, a real session graph, a command-free control, and separate cold/warm measurements with allocation and GC evidence.

- Generate command catalogs, parameter metadata and typed dispatch during every C# build; share the catalog between editor tools and runtime. Remove command-discovery and invocation reflection, including asynchronous result extraction.
- Add source-distributed compiler tooling and an installer-managed MSBuild import. Report invalid IDs, duplicate IDs, inaccessible providers, unsupported signatures and invalid queries as build diagnostics.
- Preserve graph command IDs, argument names, provider selection, cancellation and exported structural-validation fingerprints. Registry consumers use generated metadata instead of MethodInfo and ParameterInfo.
- Verify generated dispatch and failed builds in an isolated consumer, including incremental command removal and real editor assembly reload.

## 0.12.0 — 2026-11-29

- Add opt-in profiling for story timings, observed authored assets, execution snapshots and runner state. The overlay and JSON Lines logger share one collector.
- Add the searchable developer book, the playable Harbor and Lighthouse walkthrough and a repeatable benchmark runner.
- Replace durable checkpoint JSON round trips with typed copies. The store still owns its checkpoint copy, and the runner publishes the committed checkpoint after persistence succeeds.
- Share graph snapshots and their indexes across durable runners on the same content version. Keep runner state independent, and let hot reload publish a new snapshot while active runs finish on the old one.
- Bake graph revisions into exports for immutable packaged assets, with lookup enabled by default in exported games, an opt-out for runtime graph edits, and live hashing for editor reloads. Existing checkpoint revisions remain compatible.
- Index links using existing beat lookups, reuse validated content revisions for each execution snapshot, and avoid duplicate commits while an SDK timer remains suspended.
- Index text graph declarations without loading resources. Inspect binary assets outside the shared cache and load authored graphs on selection. Keep only paths and titles across editor reload and avoid rescanning on existing graph saves.
- Dispose native collection and Variant wrappers promptly during hashing and inspection. Keep edited resource identities during local edits instead of applying a second graph copy.

## 0.11.3 — 2026-11-26

- Include graphs embedded in resource containers and scenes in Browse all graphs/libraries, alongside standalone graph assets and live current-scene graphs.
- Preserve embedded graph identities when opening them; show their titles and containing asset paths. Discover resource data without instantiating scenes.
- Cover wrapped, dictionary-contained, binary, derived and scene-embedded graphs, unsaved scene graphs, picker selection and refresh after additions/deletions.

## 0.11.2 — 2026-11-26

- Reconcile editor refreshes against Godot's current edited scene after disk/project reload, including root replacement and late scene discovery, without requiring a scene-tab switch.
- Preserve open graph edits, history and explicit Library mode when rebinding the same scene; select graphs automatically when an initially empty scene finishes loading.
- Cover actual scene reload, stale-root recovery, late discovery and cold editor/session restoration in the regression suite.

## 0.11.1 — 2026-11-26

- Release editor hooks, signals, Inspector controls and the native Undo bridge before assembly serialization; restore them idempotently using named native callbacks and workspace generation guards.
- Rebuild transient panel controls, menu actions and browser caches after reload while preserving graph identity, unsaved edits, selection, view state and per-document undo/redo history.
- Invalidate scene-binding caches across reload so rehearsal and typed target resolution remain functional.
- Add isolated live-editor acceptance testing with four real external C# rebuilds, native Inspector edits, typed-resource identity checks and plugin disable/re-enable.

## 0.11.0 — 2026-11-25

- Added a two-sample launch menu, minimal restart-from-entry dialogue, and a playable file-backed shared quest using the reference host. Added walkthroughs and separate-process reward/acknowledgement recovery verification.

- Added coalesced post-persistence notifications, immutable allocation-free durable metadata, isolated observer diagnostics, and local-session forwarding.
- Make dialogue signal cleanup safe when native scene teardown has already disconnected handlers.
- Switched the reference host/local presentation adapter to notifications and replaced per-frame UTC timer reconciliation with cancellable deadline waits.

- Avoided retaining StoryPredicate.cs through an eagerly initialized exported self-typed child array; added a minimal shutdown regression and strict verifier diagnostics.
- Clarified nested-call segment semantics and added a reference participant/presentation host with allocation guidance.

- Unified local conversations and headless quests on a checkpointed durable driver.
- Added validated interpreter restore, resumable operation identities, scoped patch commit hooks, clock domains and participant/presentation policy contracts.
- Added host-injected invocation context, sandbox checkpoint export/restore, and separate-process crash/recovery tests.
- Breaking: completed segments survive cancellation; removed root-wide transactions and untracked parallel/join execution. Consumers persist checkpoints and deduplicate effects through their adapters.


## 0.10.2 — 2026-11-25

- Moved the canonical SDK into its own repository with the MIT license included in every addon installation.
- Added a white vector main-screen icon, project branding and a README screenshot placeholder.
- Added an icon registration regression, including fresh imports.
- Excluded operating-system metadata from source archives and installations.

## 0.10.1 — 2026-11-25

- Guard editor callbacks before workspace initialization and after plugin shutdown, preserving visibility requests during startup.
- Cancel stale deferred refresh and framing work on disable/reload; make plugin teardown safe and repeatable.
- Added isolated editor regressions for early callbacks, pending framing during disable, and re-enabling the plugin.

## 0.10.0 — 2026-11-22

- Added optional session components for dialogue surfaces, shared control leases, speaker registration, deferred commit effects, design-canvas layout and visibility lifecycle. Bare hosts instantiate none of them.
- Added independent illustration content/view/provider and typed Godot.ShowImage; core action kinds and session export schema remain unchanged.
- Added neutral capture/release events and explicit request-scoped provider contributors. Deferred batches detach before completion callbacks, and sibling components release on session exit.
- Updated the isolated sample to compose controls/appearance with the default adapter; added lifecycle, cancellation, overlapping ownership and independent-provider tests.

## 0.9.0 — 2026-11-22

- Added reusable, validated conditions with canonical fact read permissions and event-driven visibility.
- Added scoped binding discovery/lifecycle and consumer-owned scene health/command validation contracts.
- Added typed invocation-local inputs for root and nested graphs, including sandbox input controls.
- Added provider help/rehearsal metadata, generic trigger repeat/readiness policy and staged session completion.
- Added optional native Godot animation, sound and visibility providers without changing the core action schema.
- Migrated the isolated sample to the native visibility provider and expanded runtime/editor coverage.

## 0.8.0

- Select registered commands directly on StoryCall; IDs and typed arguments are saved with each graph call. Removed StoryCommandDefinition and the need for command assets.
- CommandProviders is now a relative NodePath list. Adapter/runner APIs use managed provider lists, with no unused routing keys or temporary Godot dictionaries.
- Migrated the isolated sample, and added persistence, native Inspector, provider identity and ambiguity regressions.


## 0.7.0 — 2026-11-22

- Restricted core actions to SetFact, Wait and CallCommand; removed built-in gameplay effects and domain-specific adapter methods.
- Removed image-reveal hosting, automatic UI canvases/shields, scene layout, navigation/arrival policy and reference categories from the addon.
- Added generic consumer-resource validation/description and resource-picker hooks.
- Kept state transactions, generic post-commit callbacks, dialogue controls and command scheduling independent of consumer schemas.
- Updated the isolated sample to implement its own ordinary effect providers.
- Strengthened generic dependency/schema checks without naming consumer applications.

## 0.6.0 — 2026-11-22

- Added typed access to explicitly assigned adapters and canonical fact reads through the host contract.
- Replaced the exported State field with optional PersistentState, preserving runtime State access without allocating unused game state during inspection/serialization.
- Added reusable scene foundation, startup repeat policies, scene presentation/layout and animation playback.
- Added adapter hooks for external transition readiness without game autoload dependencies.
- Inspector can select the assigned adapter directly; the sample uses visible adapter composition.
- Added independent scene-entry/transaction/readiness regression coverage.

## 0.5.1 — 2026-11-22

- Documented every host property and adapter hook in source comments.
- Grouped host Inspector fields and added collapsed setup/defaults help with the effective adapter type.
- Expanded integration guidance to distinguish direct component use, adapter injection and optional host subclassing.

## 0.5.0 — 2026-11-22

- Unified conversation orchestration, staged preflight, runner, cancellation and parallel-action queue in the addon.
- Added scene-injected StoryHostAdapter hooks for game transactions, actors, services and profiling without game dependencies.
- Moved generic image assets, scene slots and presentation commands into the package.
- Added isolated adapter lifecycle, rollback, failure recovery and image reveal regressions.
- CommandProviders now uses a name/path dictionary relative to the host; Run and Start share the same runner.

## 0.4.0 — 2026-11-22

- Shared session-independent dialogue presentation controller and scene-authored controls.
- Scoped character name/portrait overrides, event-driven actor resolvers and explicit identity hiding.
- Reusable conversation prefab, response templates, text reveal, input, error handling and pooled response buttons.
- Configurable conversation PackedScenes and an alternate sample layout with generated portrait overrides.
- Missing default portrait warnings in graph validation and isolated presentation regression coverage.

## 0.3.2 — 2026-11-22

- Enforced the reusable addon/sample dependency boundary in packaging, installation and verification.
- Added 20 boundary regression tests, including game namespaces, reflected names, resource paths, external build references and symlinks.
- Verification now builds the addon without sample code and tests the sample outside the source repository.
- Added permanent authoring instructions documenting canonical ownership and dependency direction.

## 0.3.1 — 2026-11-22

- Made `sample/` a complete Godot project with its own project file, C# build and installed addon.
- Moved every sample graph, fact, character and portrait into `sample/content/SignalHouse/`.
- Removed sample content and example-path assumptions from the reusable addon.
- Added a directly runnable sample archive, explicit import/F5 instructions, and sample dependency/installation checks.

## 0.3.0 — 2026-11-22

- Independent Godot .NET project and source-addon distribution.
- Neutral namespaces and explicit game integration contracts.
- Resource-bound facts, characters, scene references and graph execution.
- Native graph editor, contextual undo, nested graph calls and isolated rehearsal.
- Optional event-driven live session, editable dialogue view, startup triggers and scene root.
- Transactional state and inventory-service extension points.
- New Signal House example and standalone runtime/editor regressions.
- Reproducible archives, dependency audit and installation verification.
