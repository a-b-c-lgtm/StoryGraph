#!/usr/bin/env python3
"""Run the isolated StoryGraph startup, residency, and wake-burst stress workloads."""
import argparse
import json
import math
import platform
import plistlib
import shutil
import statistics
import subprocess
import tempfile
from pathlib import Path

from benchmark import source_hash
from package import install
from test_exported_revisions import PRESET, export_release, install_export_guard, run
from verify import PROJECT, engine_diagnostics

STARTUP_MODES = ('dialogue', 'cutscene', 'dialogue-unprofiled', 'cutscene-unprofiled')
REGISTRY_MODES = ('dialogue', 'dialogue-prewarmed', 'cutscene', 'cutscene-prewarmed')
PREPARATION_MODES = ('preparation-off', 'preparation-on', 'preparation-view',
                     'preparation-staged', 'preparation-targeted')
ENTRY_MODES = ('entry-off', 'entry-background-control', 'entry-background', 'entry-warmed',
               'entry-warmed-index', 'entry-targeted')
VIEW_PREPARATION_MODES = ('view-cold-eager', 'view-cold-deferred', 'view-warm-eager', 'view-warm-deferred',
                          'view-graph-only-eager', 'view-graph-only-deferred')
ACTIVATION_MODES = ('activation-breakdown', 'activation-breakdown-control')
ACTIVATION_OPTIMIZATIONS = ('activation-opt-baseline', 'activation-opt-warmup',
                            'activation-opt-certificates', 'activation-opt-combined')


def generate_rooms(project, count, sizes=None):
    directory = project / 'tests/stress_rooms'
    directory.mkdir()
    for room in range(count):
        name = f'room-{room:03}'
        header = ['[gd_resource type="Resource" script_class="StoryGraph" format=3]']
        for script in ('StoryGraph', 'StoryBeat', 'StoryLink'):
            header.append(f'[ext_resource type="Script" path="res://addons/story_graph/core/{script}.cs" id="{script}"]')
        header.extend(['[ext_resource type="Resource" path="res://content/Harbor/Facts.tres" id="Catalog"]',
                       '[ext_resource type="Resource" path="res://content/SignalHouse/Keeper.tres" id="Keeper"]'])
        beats_per_room = sizes[room] if sizes else 64
        for i in range(beats_per_room):
            kind = {0: 0, 1: 1, beats_per_room - 1: 5}.get(i, 6)
            if beats_per_room > 256 and i == beats_per_room // 2:
                kind = 1
            header.extend([f'[sub_resource type="Resource" id="b{i}"]', 'script = ExtResource("StoryBeat")',
                           f'Id = "b{i}"', f'Kind = {kind}'])
            if kind == 1:
                header.extend(['Character = ExtResource("Keeper")', f'Text = "Welcome to room {room}."'])
        for i in range(beats_per_room - 1):
            header.extend([f'[sub_resource type="Resource" id="l{i}"]', 'script = ExtResource("StoryLink")',
                           f'From = "b{i}"', f'To = "b{i+1}"'])
        beats = ', '.join(f'SubResource("b{i}")' for i in range(beats_per_room))
        links = ', '.join(f'SubResource("l{i}")' for i in range(beats_per_room - 1))
        header.extend(['[resource]', 'script = ExtResource("StoryGraph")', f'Title = "{name}"',
                       'Catalog = ExtResource("Catalog")', 'Cast = [ExtResource("Keeper")]',
                       f'Beats = Array[ExtResource("StoryBeat")]([{beats}])',
                       f'Links = Array[ExtResource("StoryLink")]([{links}])'])
        (directory/f'{name}.tres').write_text('\n'.join(header)+'\n')
        (directory/f'{name}.tscn').write_text(f'''[gd_scene format=3]

[ext_resource type="Script" path="res://addons/story_graph/runtime/StorySession.cs" id="Session"]
[ext_resource type="Script" path="res://addons/story_graph/runtime/StoryTrigger.cs" id="Trigger"]
[ext_resource type="Script" path="res://addons/story_graph/core/CutsceneDefinition.cs" id="Definition"]
[ext_resource type="Resource" path="res://tests/stress_rooms/{name}.tres" id="Graph"]

[sub_resource type="Resource" id="Story"]
script = ExtResource("Definition")
Id = "{name}"
Graph = ExtResource("Graph")
Outcomes = PackedStringArray("done")

[node name="Room" type="Node"]

[node name="Session" type="Node" parent="." node_paths=PackedStringArray("Scope")]
script = ExtResource("Session")
Scope = NodePath("..")

[node name="Trigger" type="Node" parent="." node_paths=PackedStringArray("Session")]
script = ExtResource("Trigger")
Definition = SubResource("Story")
Session = NodePath("../Session")
Repeat = 0
''')


def executable(godot, project, root, output, debug):
    editor = [godot, '--headless', '--path', str(project)]
    if not debug:
        if not (project/'SignalHouse.sln').exists():
            run(['dotnet', 'new', 'sln', '-n', 'SignalHouse'], project, output/'solution.log')
            if not (project/'SignalHouse.sln').exists():
                run(['dotnet', 'new', 'sln', '-n', 'SignalHouse', '--format', 'sln'],
                    project, output/'solution-format.log')
            run(['dotnet', 'sln', 'SignalHouse.sln', 'add', 'SignalHouse.csproj'], project, output/'add-project.log')
        install_export_guard(project)
        (project/'export_presets.cfg').write_text(PRESET.replace('Revision Fixture', 'Stress Fixture')
                                                      .replace('org.storygraph.revisionfixture', 'org.storygraph.stress'))
    run(['dotnet', 'build', 'SignalHouse.csproj', '-v', 'quiet'], project, output/'build.log')
    run(editor+['--editor', '--import', '--quit'], project, output/'import.log', sdk_check=True)
    if debug:
        return [godot, '--path', str(project), '--scene', 'res://tests/Regression.tscn']
    archive = root/'StressFixture.zip'
    export_release(editor, project, 'Stress Fixture', archive, output/'export.log')
    run(['ditto', '-x', '-k', str(archive), str(root/'app')], project, output/'unpack.log')
    game, = (root/'app').glob('*.app/Contents/MacOS/*')
    return [str(game)]


def prepare_background_window(game, root, output):
    app = Path(game[0]).parents[2]
    metadata = app / 'Contents' / 'Info.plist'
    config = plistlib.loads(metadata.read_bytes())
    config['LSUIElement'] = True
    metadata.write_bytes(plistlib.dumps(config))
    run(['codesign', '--force', '--sign', '-', str(app)], root, output/'sign-background-app.log')
    helper = root/'benchmark_no_focus.dylib'
    run(['clang', '-dynamiclib', '-framework', 'AppKit',
         str(Path(__file__).with_name('benchmark_no_focus.m')), '-o', str(helper)],
        root, output/'build-background-helper.log')
    return helper


def run_background_window(game, arguments, project, log, helper):
    app = Path(game[0]).parents[2]
    stdout = log.with_suffix('.stdout')
    stderr = log.with_suffix('.stderr')
    process = subprocess.run(['open', '-g', '-n', '-W', '-a', str(app),
                              '--env', f'DYLD_INSERT_LIBRARIES={helper}', '-o', str(stdout),
                              '--stderr', str(stderr), '--args', *arguments],
                             cwd=project, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, timeout=180)
    text = ''.join(path.read_text() for path in (stdout, stderr) if path.is_file()) + process.stdout
    log.write_text(text)
    errors = engine_diagnostics(text)
    if process.returncode or errors or 'STORYGRAPH BENCHMARK FOCUS SUPPRESSION ENABLED' not in text:
        raise SystemExit(f'{log.name}: background launch or game diagnostics failed. See {log}.')
    print(f'PASS · {log.stem}', flush=True)


def statistics_for(values):
    values = sorted(values)
    return {'median': statistics.median(values), 'p95': values[math.ceil(len(values)*.95)-1],
            'max': values[-1]}


def series_for(samples):
    keys = samples[0].keys() - {'iteration', 'temperature'}
    series = {key: [row[key] for row in samples if row[key] is not None] for key in sorted(keys)}
    return {key: statistics_for(values) for key, values in series.items() if values}


def summarize(output, cases, repeats):
    summary = {}
    for label, mode, _, _ in cases:
        trials = [json.loads((output/f'{label}-{i}.json').read_text())['result'] for i in range(repeats)]
        if mode in STARTUP_MODES or mode in REGISTRY_MODES:
            summary[label] = {temperature: series_for([row for trial in trials for row in trial
                                                       if row['temperature'] == temperature])
                              for temperature in ('cold', 'warm')}
        elif mode in ENTRY_MODES or mode in VIEW_PREPARATION_MODES:
            rows = [trial[0] for trial in trials]
            summary[label] = {
                'metrics': series_for([row['metrics'] for row in rows]),
                'mount_phase_ms': series_for([row['mount_phase_ms'] for row in rows]),
                'peak_step_ms': {name: statistics_for([
                    max((step['peak_step_ms'] for step in row['preparation_phases'] if step['phase'] == name), default=0)
                    for row in rows])
                    for name in sorted({step['phase'] for row in rows for step in row['preparation_phases']})},
            }
        elif mode in ACTIVATION_MODES or mode in ACTIVATION_OPTIMIZATIONS:
            summary[label] = {}
            for temperature in ('cold', 'warm'):
                rows = [row for trial in trials for row in trial if row['temperature'] == temperature]
                phases = sorted({name for row in rows for name in (row['exclusive_phase_ms'] or {})})
                summary[label][temperature] = {
                    'metrics': series_for([row['metrics'] for row in rows]),
                    'exclusive_phase_ms': {name: statistics_for([
                        row['exclusive_phase_ms'].get(name, 0) for row in rows]) for name in phases},
                    'max_accounting_delta_ms': max(abs(row['accounting_delta_ms'] or 0) for row in rows),
                    'count': len(rows),
                }
        elif mode in ('direct', 'on-demand'):
            phases = trials[0]['samples']
            summary[label] = {
                'transition_ms': statistics_for([ms for trial in trials for ms in trial['transition_ms']]),
                'residency': [{**{'phase': row['phase'], 'visits': row['visits']},
                               **{key: statistics_for([trial['samples'][i][key] for trial in trials])
                                  for key in row.keys() - {'phase', 'visits'}}}
                              for i, row in enumerate(phases)],
            }
        else:
            summary[label] = series_for([row for trial in trials for row in trial])
    (output/'summary.json').write_text(json.dumps(summary, indent=2, sort_keys=True)+'\n')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--godot', default='godot')
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--repeats', type=int, default=3)
    parser.add_argument('--rooms', type=int, default=32)
    parser.add_argument('--laps', type=int, default=3)
    parser.add_argument('--warm-starts', type=int, default=8)
    parser.add_argument('--wake-runners', type=int, nargs='+', default=[1, 8, 32, 128])
    parser.add_argument('--wake-waves', type=int, default=20)
    workload = parser.add_mutually_exclusive_group()
    workload.add_argument('--cold-start-registry', action='store_true',
                        help='Compare startup with and without command registry prewarming.')
    workload.add_argument('--scene-preparation', action='store_true',
                          help='Compare background and targeted preparation in a three-graph scene.')
    workload.add_argument('--activation-breakdown', action='store_true',
                          help='Profile exclusive time during prepared immediate activation, cold and warm.')
    workload.add_argument('--activation-optimizations', action='store_true',
                          help='Compare activation with warm-up, export validation, and both.')
    workload.add_argument('--scene-entry', action='store_true',
                          help='Trace scene load, mount, and background preparation steps.')
    workload.add_argument('--dialogue-view-preparation', action='store_true',
                          help='Compare eager and interaction-prepared dialogue views.')
    display = parser.add_mutually_exclusive_group()
    display.add_argument('--headless-debug', action='store_true',
                         help='Run without export templates or a display. Omit rendered-first-frame timings.')
    display.add_argument('--background-window', action='store_true',
                         help='Render the macOS benchmark in a non-activating test window.')
    parser.add_argument('--preparation-frames', type=int, default=45,
                        help='Process frames between scene entry and activating the large graph.')
    parser.add_argument('--case', help='Run one named case from the selected workload.')
    args = parser.parse_args()
    if not args.headless_debug and platform.system() != 'Darwin':
        parser.error('The automated Release export uses macOS. Use --headless-debug on other hosts.')
    if min(args.repeats, args.rooms, args.laps, args.warm_starts, args.wake_waves, args.preparation_frames, *args.wake_runners) < 1:
        parser.error('Every workload count must be positive.')
    if len(set(args.wake_runners)) != len(args.wake_runners):
        parser.error('Supply each wake runner count once.')
    godot = shutil.which(args.godot)
    if godot is None:
        parser.error('Supply a Godot .NET executable with --godot.')
    output = args.output.resolve()
    output.mkdir(parents=True, exist_ok=False)
    startup_modes = REGISTRY_MODES if args.cold_start_registry else STARTUP_MODES
    cases = [(name, name, 0, args.warm_starts) for name in startup_modes]
    if args.scene_preparation:
        cases = [(name, name, 3, args.preparation_frames) for name in PREPARATION_MODES]
    elif args.scene_entry:
        cases = [(name, name, 3, args.preparation_frames) for name in ENTRY_MODES]
    elif args.dialogue_view_preparation:
        cases = [(name, name, 3, args.preparation_frames) for name in VIEW_PREPARATION_MODES]
    elif args.activation_breakdown:
        cases = [(name, name, args.warm_starts, args.preparation_frames) for name in ACTIVATION_MODES]
    elif args.activation_optimizations:
        cases = [(name, name, args.warm_starts, args.preparation_frames) for name in ACTIVATION_OPTIMIZATIONS]
    elif not args.cold_start_registry:
        cases += [(name, name, args.rooms, args.rooms*args.laps) for name in ('direct','on-demand')]
        cases += [(f'{name}-{count}', name, count, args.wake_waves)
                  for count in args.wake_runners for name in ('timer','event')]

    if args.case:
        cases = [case for case in cases if case[0] == args.case]
        if not cases:
            parser.error('The requested case is not part of this workload.')

    with tempfile.TemporaryDirectory(prefix='sg-stress-') as folder:
        root = Path(folder).resolve()
        project = root/'sample'
        shutil.copytree(PROJECT, project, ignore=shutil.ignore_patterns('.godot', 'bin', 'obj', '*.import'))
        install(project, force=False)
        if args.scene_preparation or args.scene_entry or args.dialogue_view_preparation or args.activation_breakdown or args.activation_optimizations:
            generate_rooms(project, 3, sizes=(64, 64, 384))
        elif not args.cold_start_registry:
            generate_rooms(project, args.rooms)
        config = project/'project.godot'
        config_text = config.read_text().replace('run/main_scene="res://scenes/Samples.tscn"',
                                                 'run/main_scene="res://tests/Regression.tscn"')
        config_text = config_text.replace('[rendering]', '[rendering]\ntextures/vram_compression/import_etc2_astc=true')
        if args.background_window:
            config_text = config_text.replace('[display]', '[display]\nwindow/size/no_focus=true', 1)
        config.write_text(config_text)
        metadata = {'source_sha256': source_hash(project),
                    'godot': subprocess.check_output([godot, '--version'], text=True).strip(),
                    'dotnet': subprocess.check_output(['dotnet', '--version'], text=True).strip(),
                    'hardware': (subprocess.check_output(['sysctl', '-n', 'machdep.cpu.brand_string'], text=True).strip()
                                 if platform.system() == 'Darwin' else platform.machine()),
                    'platform': platform.platform(), 'configuration': 'Debug' if args.headless_debug else 'ExportRelease',
                    'background_window': args.background_window, 'repeats': args.repeats, 'cases': cases}
        (output/'environment.json').write_text(json.dumps(metadata, indent=2)+'\n')
        game = executable(godot, project, root, output, args.headless_debug)
        helper = prepare_background_window(game, root, output) if args.background_window else None
        for trial in range(args.repeats):
            sequence = cases if trial % 2 == 0 else list(reversed(cases))
            for label, mode, size, count in sequence:
                name = f'{label}-{trial}'
                native = (mode in startup_modes or mode in PREPARATION_MODES or mode in ENTRY_MODES or mode in VIEW_PREPARATION_MODES or mode in ACTIVATION_MODES or mode in ACTIVATION_OPTIMIZATIONS) and not args.headless_debug
                display = ['--windowed', '--resolution', '1152x720'] if native else ['--headless']
                if native and (mode in PREPARATION_MODES or mode in ENTRY_MODES or mode in VIEW_PREPARATION_MODES or mode in ACTIVATION_MODES or mode in ACTIVATION_OPTIMIZATIONS):
                    display += ['--always-on-top']
                display += ['--max-fps', '60']
                result = output/f'{name}.json'
                arguments = display + ['--', '--story-stress', mode, str(result), str(size), str(count)]
                log = output/f'{name}.log'
                if native and args.background_window:
                    run_background_window(game, arguments, root, log, helper)
                else:
                    run(game + arguments, root, log, sdk_check=True)
                if not result.is_file():
                    raise SystemExit(f'The benchmark did not write {result.name}. See {log}.')
                measured = json.loads(result.read_text())
                if measured['exported'] != (not args.headless_debug) or measured['rendered'] != native:
                    raise SystemExit(f'Unexpected build or display mode in {result.name}.')
    summarize(output, cases, args.repeats)


if __name__ == '__main__':
    main()
