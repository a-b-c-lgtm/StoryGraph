#!/usr/bin/env python3
"""Run comparable SDK workloads in fresh Godot processes and save raw results."""
import argparse
import hashlib
import json
import platform
import statistics
import subprocess
import tempfile
from pathlib import Path

from verify import engine_diagnostics

ROOT = Path(__file__).resolve().parents[1]


def captured(command, cwd=ROOT):
    return subprocess.check_output(command, cwd=cwd, text=True).strip()


def source_hash(path):
    digest = hashlib.sha256()
    for file in sorted(path.rglob('*')):
        if file.is_file() and file.suffix in ('.cs', '.tres', '.tscn', '.csproj') and not any(part in ('.godot', 'bin', 'obj') for part in file.relative_to(path).parts):
            digest.update(str(file.relative_to(path)).encode())
            digest.update(file.read_bytes())
    return digest.hexdigest()


def run(args):
    output = args.output.resolve()
    output.mkdir(parents=True, exist_ok=False)
    subprocess.run(['dotnet', 'build', 'SignalHouse.csproj', '-v', 'quiet'], cwd=ROOT/'sample', check=True)
    metadata = dict(commit=captured(['git', 'rev-parse', 'HEAD']),
                    dirty=bool(captured(['git', 'status', '--porcelain'])),
                    source_sha256=source_hash(ROOT/'sample'), dotnet=captured(['dotnet', '--version'], ROOT/'sample'),
                    godot=captured([args.godot, '--version']), platform=platform.platform(),
                    hardware=captured(['sysctl', '-n', 'machdep.cpu.brand_string']) if platform.system() == 'Darwin' else platform.machine(),
                    configuration='Debug', native=args.native, repeats=args.repeats, modes=args.modes)
    (output/'environment.json').write_text(json.dumps(metadata, indent=2)+'\n')
    summary = {}
    with tempfile.TemporaryDirectory(prefix='sg-benchmark-') as data:
        for mode in args.modes:
            runs = []
            for trial in range(args.repeats):
                result = output/f'{mode}-{trial}.json'
                command = [args.godot, '--path', str(ROOT/'sample'), '--verbose',
                           '--scene', 'res://tests/Regression.tscn']
                command += ['--windowed', '--resolution', '1152x720'] if args.native else ['--headless']
                command += ['--', '--story-benchmark', str(result), mode]
                import os
                env = dict(os.environ, XDG_DATA_HOME=data)
                with (output/f'{mode}-{trial}.log').open('w') as log:
                    subprocess.run(command, stdout=log, stderr=subprocess.STDOUT, env=env, check=True, timeout=180)
                diagnostics = engine_diagnostics((output/f'{mode}-{trial}.log').read_text())
                if diagnostics:
                    raise SystemExit(f'{mode}-{trial}: {diagnostics[0]}')
                run_result = json.loads(result.read_text())
                if run_result['dropped']:
                    raise SystemExit(f'{mode}-{trial}: profiler dropped records')
                runs.append(run_result)
                print(f'{mode} {trial+1}/{args.repeats}', flush=True)
            mode_summary = {}
            for key, value in runs[0].items():
                if isinstance(value, dict) and 'median_ms' in value:
                    mode_summary[key] = {field: statistics.median(run[key][field] for run in runs)
                                         for field in ('median_ms', 'p95_ms', 'median_allocated_bytes')}
                    mode_summary[key]['run_median_ms_range'] = [min(run[key]['median_ms'] for run in runs),
                                                               max(run[key]['median_ms'] for run in runs)]
                elif isinstance(value, (int, float)):
                    mode_summary[key] = statistics.median(run[key] for run in runs)
                else:
                    mode_summary[key] = [run[key] for run in runs]
            summary[mode] = mode_summary
            (output/'summary.json').write_text(json.dumps(summary, indent=2)+'\n')


def compare(args):
    first_meta, next_meta = [json.loads((path/'environment.json').read_text()) for path in (args.before, args.after)]
    keys = ('dotnet', 'godot', 'platform', 'hardware', 'configuration', 'native', 'modes', 'repeats')
    different = [key for key in keys if first_meta[key] != next_meta[key]]
    if different:
        raise SystemExit('Incompatible benchmark environments: '+', '.join(different))
    first, next_ = [json.loads((path/'summary.json').read_text()) for path in (args.before, args.after)]
    if any(first[mode].keys() != next_[mode].keys() for mode in first):
        raise SystemExit('Benchmark workloads differ.')
    comparison = {}
    for mode in first:
        comparison[mode] = {}
        for key, before in first[mode].items():
            after = next_[mode][key]
            if isinstance(before, dict) and 'median_ms' in before:
                comparison[mode][key] = dict(before=before, after=after,
                    change_percent=100*(after['median_ms']/before['median_ms']-1) if before['median_ms'] else None)
            elif isinstance(before, (float, int)):
                comparison[mode][key] = dict(before=before, after=after)
    args.output.write_text(json.dumps(comparison, indent=2)+'\n')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest='command', required=True)
    runner = commands.add_parser('run')
    runner.add_argument('--godot', default='godot')
    runner.add_argument('--output', type=Path, required=True)
    runner.add_argument('--repeats', type=int, default=5)
    runner.add_argument('--modes', nargs='+', choices=('off', 'log', 'overlay'), default=['off', 'log', 'overlay'])
    runner.add_argument('--native', action='store_true')
    diff = commands.add_parser('compare')
    diff.add_argument('before', type=Path)
    diff.add_argument('after', type=Path)
    diff.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    if args.command == 'run' and (args.repeats < 1 or len(args.modes) != len(set(args.modes))):
        parser.error('Supply a positive repeat count and unique modes.')
    (run if args.command == 'run' else compare)(args)


if __name__ == '__main__':
    main()
