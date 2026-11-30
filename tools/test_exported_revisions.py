#!/usr/bin/env python3
"""Verify baked revisions and compare them with live hashing in a macOS Release export."""
import argparse
import json
import platform
import shutil
import statistics
import subprocess
import sys
import tempfile
from pathlib import Path

from benchmark import source_hash
from verify import PROJECT, engine_diagnostics

PRESET = '''[preset.0]
name="Revision Fixture"
platform="macOS"
runnable=true
dedicated_server=false
custom_features=""
export_filter="all_resources"
include_filter=""
exclude_filter=""
export_path=""
patches=PackedStringArray()
encryption_include_filters=""
encryption_exclude_filters=""
seed=0
encrypt_pck=false
encrypt_directory=false
script_export_mode=2

[preset.0.options]
application/bundle_identifier="org.storygraph.revisionfixture"
application/short_version="1.0"
application/version="1.0"
codesign/codesign=0
'''


def run(command, project, log, *, sdk_check=False):
    with log.open('w') as stream:
        result = subprocess.run(command, cwd=project, stdout=stream, stderr=subprocess.STDOUT, timeout=180)
    errors = engine_diagnostics(log.read_text()) if sdk_check else []
    if result.returncode or errors:
        raise SystemExit(f'{log.name}: exit {result.returncode}, {errors[:3]}. See {log}.')
    print(f'PASS · {log.stem}', flush=True)


EXPORT_GUARD = Path(__file__).with_name('export_guard')
GUARD_COMPLETED = 'STORYGRAPH FIXTURE EXPORT GC REGION COMPLETED'


def install_export_guard(project):
    """Enable the editor-only guard in a disposable export fixture."""
    plugin = 'res://addons/story_graph/plugin.cfg'
    guard = 'res://addons/benchmark_export_guard/plugin.cfg'
    shutil.copytree(EXPORT_GUARD, project/'addons/benchmark_export_guard')
    config = project/'project.godot'
    text = config.read_text()
    original = f'enabled=PackedStringArray("{plugin}")'
    if text.count(original) != 1:
        raise SystemExit('The export fixture must enable the StoryGraph editor plugin.')
    config.write_text(text.replace(original, f'enabled=PackedStringArray("{plugin}", "{guard}")'))


def export_release(editor, project, preset, archive, log):
    run(editor+['--export-release', preset, str(archive)], project, log, sdk_check=True)
    if sum(line.startswith(GUARD_COMPLETED + ' (') for line in log.read_text().splitlines()) != 1:
        raise SystemExit(f'{log.name}: the export GC guard did not complete. See {log}.')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--godot', default='godot')
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--repeats', type=int, default=5)
    args = parser.parse_args()
    if platform.system() != 'Darwin' or args.repeats < 0:
        parser.error('Use macOS and a nonnegative repeat count.')
    output = args.output.resolve()
    output.mkdir(parents=True)
    godot = shutil.which(args.godot)
    if godot is None:
        parser.error('Supply the path to a Godot .NET editor.')
    environment = {
        'source_sha256': source_hash(PROJECT),
        'godot': subprocess.check_output([godot, '--version'], text=True).strip(),
        'platform': platform.platform(),
        'hardware': subprocess.check_output(['sysctl', '-n', 'machdep.cpu.brand_string'], text=True).strip(),
        'dotnet': subprocess.check_output(['dotnet', '--version'], text=True).strip(),
        'configuration': 'ExportRelease',
        'repeats': args.repeats,
    }
    (output/'environment.json').write_text(json.dumps(environment, indent=2)+'\n')
    with tempfile.TemporaryDirectory(prefix='sg-exported-revisions-') as work:
        root = Path(work).resolve()
        project = root/'sample'
        shutil.copytree(PROJECT, project, ignore=shutil.ignore_patterns('.godot', 'bin', 'obj', '*.import'))
        config = project/'project.godot'
        config.write_text(config.read_text()
                          .replace('run/main_scene="res://scenes/Samples.tscn"', 'run/main_scene="res://tests/Regression.tscn"')
                          .replace('[rendering]', '[rendering]\ntextures/vram_compression/import_etc2_astc=true'))
        install_export_guard(project)
        (project/'export_presets.cfg').write_text(PRESET)
        if not (project/'SignalHouse.sln').exists():
            run(['dotnet', 'new', 'sln', '-n', 'SignalHouse'], project, output/'solution.log')
            if not (project/'SignalHouse.sln').exists():
                run(['dotnet', 'new', 'sln', '-n', 'SignalHouse', '--format', 'sln'], project, output/'solution-format.log')
            run(['dotnet', 'sln', 'SignalHouse.sln', 'add', 'SignalHouse.csproj'], project, output/'add-project.log')
        run(['dotnet', 'build', 'SignalHouse.csproj', '-v', 'quiet'], project, output/'build.log')
        editor = [godot, '--headless', '--verbose', '--path', str(project)]
        run(editor+['--editor', '--import', '--quit'], project, output/'import.log', sdk_check=True)
        runtime = editor+['--scene', 'res://tests/Regression.tscn', '--']
        checkpoint = output/'checkpoint.json'
        run(runtime+['--sdk-build-revision-fixtures'], project, output/'fixtures.log', sdk_check=True)
        run(runtime+['--sdk-write-revision-checkpoint', str(checkpoint)], project, output/'checkpoint.log', sdk_check=True)
        archive = root/'RevisionFixture.zip'
        export_release(editor, project, 'Revision Fixture', archive, output/'export.log')
        run(['ditto', '-x', '-k', str(archive), str(root/'app')], project, output/'unpack.log')
        executable, = (root/'app').glob('*.app/Contents/MacOS/*')
        launch = [str(executable), '--headless', '--verbose', '-ApplePersistence', 'NO', '--']
        mounted_index = output/'exported-embedded.idx'
        run(launch+['--sdk-verify-exported-revisions', str(checkpoint), str(mounted_index)],
            root, output/'exported-revisions.log', sdk_check=True)
        dump = output/'dumped-index.json'
        run([sys.executable, str(Path(__file__).with_name('dump_revision_index.py')),
             str(mounted_index), '--json'], root, dump)
        index, = json.loads(dump.read_text())
        entry, = index['entries']
        if index['format_version'] != 2 or 'structural_validation' not in entry or not entry['path'].startswith('res://tests/ExportRevisionEmbedded.tres::'):
            raise SystemExit('Dumped index did not contain the expected embedded revision.')
        if json.loads(checkpoint.read_text())['Interpreter']['Revisions'].get(entry['path']) != entry['revision']:
            raise SystemExit('Dumped revision did not match the live checkpoint.')
        for trial in range(args.repeats):
            modes = ('live', 'baked') if trial % 2 == 0 else ('baked', 'live')
            for mode in modes:
                prefix = output/f'{mode}-{trial}'
                run(launch+['--sdk-benchmark-exported-revisions', str(prefix.with_suffix('.json')), mode],
                    root, prefix.with_suffix('.log'), sdk_check=True)

    if args.repeats:
        summary = {}
        for mode in ('live', 'baked'):
            rows = [json.loads((output/f'{mode}-{i}.json').read_text()) for i in range(args.repeats)]
            summary[mode] = {
                workload: {field: statistics.median(row[workload][field] for row in rows)
                           for field in ('median_ms', 'p95_ms', 'median_allocated_bytes')}
                for workload in ('start', 'restore')
            }
        (output/'summary.json').write_text(json.dumps(summary, indent=2)+'\n')


if __name__ == '__main__':
    main()
