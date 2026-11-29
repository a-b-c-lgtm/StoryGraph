#!/usr/bin/env python3
"""Verify baked revisions and compare them with live hashing in a macOS Release export."""
import argparse
import json
import platform
import shutil
import statistics
import subprocess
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
        run(editor+['--export-release', 'Revision Fixture', str(archive)], project, output/'export.log', sdk_check=True)
        run(['ditto', '-x', '-k', str(archive), str(root/'app')], project, output/'unpack.log')
        executable, = (root/'app').glob('*.app/Contents/MacOS/*')
        launch = [str(executable), '--headless', '--verbose', '-ApplePersistence', 'NO', '--']
        run(launch+['--sdk-verify-exported-revisions', str(checkpoint)],
            root, output/'exported-revisions.log', sdk_check=True)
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
