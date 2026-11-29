#!/usr/bin/env python3
"""Prepare the standalone SQLite example or compare it with the whole-file baseline."""
import argparse
import hashlib
import json
import math
import platform
import shutil
import statistics
import subprocess
import tempfile
from pathlib import Path

from package import ROOT, install
from verify import engine_diagnostics

EXAMPLE = ROOT / 'sample/examples/sqlite'
SCENE = 'res://CheckpointExample.tscn'


def prepare(project):
    project.mkdir(parents=True, exist_ok=False)
    for source in sorted(EXAMPLE.iterdir()):
        if source.is_file() and (source.suffix in ('.cs', '.in') or source.name.endswith('.cs.uid')):
            shutil.copyfile(source, project / source.name.removesuffix('.in'))
    install(project, force=False)


def run_logged(command, project, log_path, *, engine=False):
    with log_path.open('w') as log:
        result = subprocess.run(command, cwd=project, stdout=log, stderr=subprocess.STDOUT, timeout=180)
    diagnostics = engine_diagnostics(log_path.read_text()) if engine else []
    if result.returncode or diagnostics:
        raise SystemExit(f'{log_path.name}: exit {result.returncode}, {diagnostics[:3]}. See {log_path}')


def launch(godot, project, output, repeats, scratch):
    run_logged(['dotnet', 'build', 'SqliteCheckpoint.csproj', '-v', 'quiet'], project, output/'build.log')
    command = [godot, '--headless', '--verbose', '--path', str(project)]
    run_logged(command+['--editor', '--import', '--quit'], project, output/'import.log', engine=True)
    runtime = command + ['--scene', SCENE, '--']
    for stage in ('interrupt', 'restore'):
        log = output/f'recovery-{stage}.log'
        run_logged(runtime+['--sqlite-recovery', stage, str(scratch/'recovery.db')], project, log, engine=True)
        if 'PASS ·' not in log.read_text():
            raise SystemExit(f'Missing recovery assertions in {log}')
        print(f'PASS · recovery-{stage}', flush=True)

    for trial in range(repeats):
        modes = ('file', 'sqlite') if trial % 2 == 0 else ('sqlite', 'file')
        for mode in modes:
            name = f'{mode}-{trial}'
            result = scratch/f'{name}.json'
            run_logged(runtime+['--checkpoint-benchmark', mode, str(result)], project, output/f'{name}.log', engine=True)
            shutil.copyfile(result, output/result.name)
            print(f'PASS · {name}', flush=True)


def summarize(output, repeats):
    data = {mode: [json.loads((output/f'{mode}-{i}.json').read_text()) for i in range(repeats)]
            for mode in ('file', 'sqlite')}
    summary = {}
    shape_keys = ('quests', 'facts', 'depth', 'inputs', 'worldKiB', 'checkpoint_bytes')
    reference = {key: data['file'][0][key] for key in shape_keys}
    for mode, trials in data.items():
        if any({key: run[key] for key in shape_keys} != reference or len(run['rows']) != 20 for run in trials):
            raise SystemExit('Benchmark fixtures or measured batch counts differ.')
        if any(row['commits'] != reference['quests'] * 2 for run in trials for row in run['rows']):
            raise SystemExit('Unexpected commit count.')
        entry = {**reference, **{k: trials[0][k] for k in ('document_bytes', 'sqlite_version')}}
        for key in trials[0]['rows'][0].keys() - {'trial'}:
            runs = [sorted(row[key] for row in trial['rows']) for trial in trials]
            medians = [statistics.median(run) for run in runs]
            entry[key] = {'median': statistics.median(medians),
                          'p95': statistics.median(run[math.ceil(len(run)*.95)-1] for run in runs),
                          'median_range': [min(medians), max(medians)]}
        summary[mode] = entry
    (output/'summary.json').write_text(json.dumps(summary, indent=2, sort_keys=True)+'\n')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest='command', required=True)
    setup = commands.add_parser('prepare', help='Assemble the standalone Godot project')
    setup.add_argument('--output', type=Path, required=True)
    benchmark = commands.add_parser('run', help='Test recovery and run the paired benchmark')
    benchmark.add_argument('--godot', default='godot')
    benchmark.add_argument('--output', type=Path, required=True)
    benchmark.add_argument('--repeats', type=int, default=5)
    args = parser.parse_args()

    output = args.output.resolve()
    if args.command == 'prepare':
        prepare(output)
        print(f'Standalone SQLite example: {output}')
        return
    if args.repeats < 1:
        parser.error('--repeats must be positive.')
    godot = shutil.which(args.godot)
    if godot is None:
        parser.error('Supply a Godot .NET executable with --godot.')
    output.mkdir(parents=True, exist_ok=False)
    with tempfile.TemporaryDirectory(prefix='storygraph-sqlite-') as folder:
        scratch = Path(folder).resolve()
        project = scratch/'project'
        prepare(project)
        metadata = {
            'godot': subprocess.check_output([godot, '--version'], text=True).strip(),
            'dotnet': subprocess.check_output(['dotnet', '--version'], text=True).strip(),
            'platform': platform.platform(),
            'hardware': (subprocess.check_output(['sysctl', '-n', 'machdep.cpu.brand_string'], text=True).strip()
                         if platform.system() == 'Darwin' else platform.machine()),
            'configuration': 'Debug',
            'repeats': args.repeats,
            'addon_manifest_sha256': hashlib.sha256((project/'addons/story_graph/package.json').read_bytes()).hexdigest(),
            'example_sha256': {path.name: hashlib.sha256(path.read_bytes()).hexdigest()
                               for path in sorted(project.iterdir()) if path.is_file()},
        }
        (output/'environment.json').write_text(json.dumps(metadata, indent=2)+'\n')
        launch(godot, project, output, args.repeats, scratch)
    summarize(output, args.repeats)


if __name__ == '__main__':
    main()
