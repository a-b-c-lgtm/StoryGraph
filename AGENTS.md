# Story Graph independence rule

Story Graph is an independent, reusable package. It must build, install, and run its sample after this directory is copied outside the host game's repository.

- Canonical reusable source: `addons/story_graph/` relative to this SDK directory. Other addon copies are generated installations, not independent sources to edit.
- Never introduce a dependency on any host game code, namespaces, assemblies, assets, scene paths, autoloads, save schemas, or project/build files. Do not copy game implementations into the package to work around this rule.
- The reusable addon cannot depend on its sample. Keep all sample-specific content and adapters under `sample/`.
- Integrate games through package-owned interfaces, command providers, and `StoryHostIntegration`. The game implements and registers its adapter; the package never references the game.
- Do not resolve references through parent directories, absolute developer-machine paths, external symlinks, or undeclared build properties. Keep the sample self-contained.
- Run `python3 tools/test_independence.py` and `python3 tools/independence.py`. Packaging, installation, and verification must enforce the same guard.
- Run `tools/verify.py` to build the addon without sample/game code and test the sample from an isolated temporary directory. Do not replace this with an in-repository-only build.

- Keep core actions limited to SetFact, Wait and CallCommand. Consumer effects and their resource schemas live in consumer command providers.
- Do not add application-specific exports to StorySession or gameplay categories to generic binding identities.
