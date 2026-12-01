#!/usr/bin/env python3
"""Measure real command/query dispatch and interleave identical workloads across SDK builds."""
import argparse
import hashlib
import json
import math
import os
import platform
import shutil
import statistics
import subprocess
import tarfile
import tempfile
from pathlib import Path

from benchmark import source_hash
from independence import check_sdk
from stress import executable
from verify import engine_diagnostics

ROOT=Path(__file__).resolve().parents[1]
SCENARIOS=('commands','queries','graph')
IGNORE=shutil.ignore_patterns('.git','.godot','bin','obj','__pycache__','*.import')
BUILD_IMPORT='  <Import Project="addons/story_graph/build/StoryGraph.Commands.targets" />'

def captured(command,cwd=ROOT):return subprocess.check_output(command,cwd=cwd,text=True).strip()

def prepare(sdk,directory,godot,logs,debug):
    problems=check_sdk(sdk)
    if problems:raise SystemExit('SDK independence failed:\n'+'\n'.join(problems))
    project=directory/'sample';shutil.copytree(ROOT/'sample',project,ignore=IGNORE)
    # Both builds receive the CURRENT benchmark fixtures, providers and scene entrypoint.
    # Only their installed SDK implementation and required build import differ.
    if not (sdk/'addons/story_graph/build/StoryGraph.Commands.targets').exists():
        csproj=project/'SignalHouse.csproj';csproj.write_text(csproj.read_text().replace(BUILD_IMPORT+'\n',''))
    subprocess.run(['python3',str(sdk/'tools/package.py'),'install',str(project)],check=True)
    config=project/'project.godot';config.write_text(config.read_text().replace('run/main_scene="res://scenes/Samples.tscn"','run/main_scene="res://tests/Regression.tscn"').replace('[rendering]','[rendering]\ntextures/vram_compression/import_etc2_astc=true'))
    logs.mkdir(parents=True)
    command=executable(godot,project,directory,logs,debug)
    fixture_hash=hashlib.sha256()
    for name in ('DispatchBenchmarkProvider.cs','StoryDispatchPerformance.cs','PackageRegression.cs'):
        fixture_hash.update(name.encode());fixture_hash.update((project/'tests'/name).read_bytes())
    metadata={'sdk_source_sha256':source_hash(project/'addons/story_graph'),'project_source_sha256':source_hash(project),'fixture_sha256':fixture_hash.hexdigest()}
    return command,metadata

def summarize(output,labels,repeats):
    summary={}
    for label in labels:
        summary[label]={}
        for scenario in SCENARIOS:
            trials=[json.loads((output/label/f'{scenario}-{i}.json').read_text()) for i in range(repeats)]
            ids=trials[0]['command_ids']
            if any(row['command_ids']!=ids or row['scenario']!=scenario or row['schema']!=2 or not all(row['checks'].values()) for row in trials):raise SystemExit('Dispatch fixture or correctness checks changed between trials.')
            if any(row['metrics'].keys()!=trials[0]['metrics'].keys() for row in trials):raise SystemExit('Dispatch workload keys changed.')
            entry={}
            for name in trials[0]['metrics']:
                rows=[trial['metrics'][name] for trial in trials]
                shape={(row['batches'],row['operations_per_batch']) for row in rows}
                if len(shape)!=1:raise SystemExit('Dispatch batch sizes changed.')
                medians=[row['median_ns_per_operation'] for row in rows]
                entry[name]={
                    'batches':rows[0]['batches'],'operations_per_batch':rows[0]['operations_per_batch'],
                    'median_ns_per_operation':statistics.median(medians),
                    'p95_ns_per_operation':(sorted(medians)[math.ceil(len(medians)*.95)-1] if rows[0]['batches']==1 else statistics.median(row['p95_ns_per_operation'] for row in rows)),
                    'median_allocated_bytes_per_operation':statistics.median(row['median_allocated_bytes_per_operation'] for row in rows),
                    'run_median_ns_range':[min(medians),max(medians)],
                    **{field:statistics.median(row[field] for row in rows) for field in ('gen0_collections','gen1_collections','gen2_collections')}}
            summary[label][scenario]=entry
    (output/'summary.json').write_text(json.dumps(summary,indent=2)+'\n')
    if len(labels)==2:
        comparison={}
        for scenario in SCENARIOS:
            comparison[scenario]={}
            for name,before in summary[labels[0]][scenario].items():
                after=summary[labels[1]][scenario][name]
                if (before['batches'],before['operations_per_batch'])!=(after['batches'],after['operations_per_batch']):raise SystemExit('Compared workload shapes differ.')
                a,b=before['median_ns_per_operation'],after['median_ns_per_operation']
                comparison[scenario][name]={'before':before,'after':after,'change_percent':100*(b/a-1) if a else None}
        # The providers must be identical, including unused catalog entries.
        for scenario in SCENARIOS:
            first=json.loads((output/labels[0]/f'{scenario}-0.json').read_text())
            second=json.loads((output/labels[1]/f'{scenario}-0.json').read_text())
            if first['command_ids']!=second['command_ids']:raise SystemExit('Compared command catalogs differ.')
        (output/'comparison.json').write_text(json.dumps(comparison,indent=2)+'\n')

def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--godot',default='godot');parser.add_argument('--output',type=Path,required=True)
    parser.add_argument('--repeats',type=int,default=10)
    source=parser.add_mutually_exclusive_group()
    source.add_argument('--baseline-ref',help='Historical ref in this SDK repository; extracted only into a temporary directory.')
    source.add_argument('--baseline-sdk',type=Path,help='Another self-contained SDK checkout.')
    parser.add_argument('--headless-debug',action='store_true',help='Use Debug without export templates. Default is a headless macOS Release export.')
    args=parser.parse_args()
    if args.repeats<1:parser.error('Supply a positive repeat count.')
    if not args.headless_debug and platform.system()!='Darwin':parser.error('Use --headless-debug outside macOS.')
    godot=shutil.which(args.godot)
    if godot is None:parser.error('Supply a Godot .NET executable.')
    output=args.output.resolve();output.mkdir(parents=True,exist_ok=False)
    metadata={'godot':captured([godot,'--version']),'dotnet':captured(['dotnet','--version']),
        'hardware':captured(['sysctl','-n','machdep.cpu.brand_string']) if platform.system()=='Darwin' else platform.machine(),
        'platform':platform.platform(),'configuration':'Debug' if args.headless_debug else 'ExportRelease',
        'repeats':args.repeats,'scenarios':SCENARIOS,'rendered':False,'tiered_compilation':False,
        'order':'Alternate baseline/current order each trial; rotate scenario order each trial.',
        'baseline_ref':args.baseline_ref,'current_commit':captured(['git','rev-parse','HEAD']),
        'current_dirty':bool(captured(['git','status','--porcelain']))}
    with tempfile.TemporaryDirectory(prefix='sg-dispatch-') as work:
        temporary=Path(work).resolve();sources={}
        if args.baseline_ref:
            baseline_commit=captured(['git','rev-parse','--verify',args.baseline_ref+'^{commit}'])
            archive=temporary/'baseline.tar'
            with archive.open('wb') as stream:subprocess.run(['git','archive','--format=tar',baseline_commit],cwd=ROOT,stdout=stream,check=True)
            baseline=temporary/'baseline-sdk';baseline.mkdir()
            with tarfile.open(archive) as bundle:bundle.extractall(baseline,filter='data')
            metadata['baseline_commit']=baseline_commit
            sources['baseline']=baseline
        elif args.baseline_sdk:sources['baseline']=args.baseline_sdk.resolve()
        sources['current']=ROOT
        games={};builds={}
        for label,sdk in sources.items():
            directory=temporary/label;directory.mkdir();(output/label).mkdir()
            games[label],builds[label]=prepare(sdk,directory,godot,output/label/'build',args.headless_debug)
        if len({build['fixture_sha256'] for build in builds.values()})!=1:raise SystemExit('Compared fixture sources differ.')
        metadata['builds']=builds;(output/'environment.json').write_text(json.dumps(metadata,indent=2)+'\n')
        labels=list(sources)
        for trial in range(args.repeats):
            order=labels if trial%2==0 else list(reversed(labels))
            scenarios=SCENARIOS[trial%len(SCENARIOS):]+SCENARIOS[:trial%len(SCENARIOS)]
            for scenario in scenarios:
                for label in order:
                    result=output/label/f'{scenario}-{trial}.json';log=output/label/f'{scenario}-{trial}.log'
                    command=games[label]+['--headless','--','--story-dispatch-benchmark',str(result),scenario]
                    env=dict(os.environ,XDG_DATA_HOME=str(temporary/label/'user-data'),DOTNET_TieredCompilation='0')
                    with log.open('w') as stream:run=subprocess.run(command,cwd=temporary,stdout=stream,stderr=subprocess.STDOUT,env=env,timeout=180)
                    text=log.read_text();errors=engine_diagnostics(text)
                    if run.returncode or errors or 'STORYGRAPH DISPATCH BENCHMARK PASSED' not in text or not result.is_file():raise SystemExit(f'Dispatch benchmark failed: {log}; {errors[:2]}')
                    print(f'PASS · {label}/{scenario}-{trial}',flush=True)
        summarize(output,labels,args.repeats)
    print('Dispatch benchmark complete: '+str(output),flush=True)

if __name__=='__main__':main()
