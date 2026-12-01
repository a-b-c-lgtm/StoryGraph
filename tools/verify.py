#!/usr/bin/env python3
"""Check independence, build the addon alone, and test a clean isolated sample."""
import argparse,json,platform,re,shutil,subprocess,sys,tempfile,time
import xml.etree.ElementTree as ET
from pathlib import Path
from independence import check_sdk,errors
ROOT=Path(__file__).resolve().parents[1]
PROJECT=ROOT/'sample'

def engine_diagnostics(output):
    """Never suppress shutdown resources, leaked instances, or script errors."""
    lines=re.sub(r'\x1b\[[0-9;]*m','',output).splitlines()
    return [line for line in lines if line.startswith(('ERROR:','SCRIPT ERROR:','handle_crash:','Leaked instance:','Resource still in use:')) or 'Failed to unload assemblies' in line or re.match(r'WARNING: \d+ ObjectDB instances? (?:was|were) leaked at exit',line)]

def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--godot',default='godot');parser.add_argument('--output',type=Path)
    parser.add_argument('--project',type=Path,default=PROJECT);args=parser.parse_args()
    source=args.project.resolve()
    problems=check_sdk(ROOT)+errors(source)
    if problems:raise SystemExit('Story Graph independence check failed:\n'+'\n'.join(problems))
    out=(args.output or Path(tempfile.mkdtemp(prefix='story-graph-verification-'))).resolve();out.mkdir(parents=True,exist_ok=True)
    workspace=Path(tempfile.mkdtemp(prefix='story-graph-isolated-')).resolve()
    project=workspace/'sample';consumer=workspace/'addon-consumer'
    ignore=shutil.ignore_patterns('.git','.godot','bin','obj','dist','__pycache__','*.import')
    shutil.copytree(source,project,ignore=ignore)
    # A separate build containing only the addon catches accidental dependencies
    # on sample types as well as game types. It has no ancestor game MSBuild files.
    shutil.copytree(ROOT/'addons/story_graph',consumer/'addons/story_graph',ignore=ignore)
    original=ET.parse(source/'SignalHouse.csproj').getroot()
    csproj=ET.Element('Project',Sdk=original.attrib['Sdk']);group=ET.SubElement(csproj,'PropertyGroup')
    for name,value in [('TargetFramework',original.findtext('.//TargetFramework','net8.0')),('EnableDynamicLoading','true'),('Nullable','enable')]:ET.SubElement(group,name).text=value
    ET.SubElement(csproj,'Import',Project='addons/story_graph/build/StoryGraph.Commands.targets')
    ET.ElementTree(csproj).write(consumer/'StoryGraphBoundary.csproj',encoding='unicode')
    (consumer/'project.godot').write_text('config_version=5\n[application]\nconfig/name="Story Graph isolated addon build"\n[dotnet]\nproject/assembly_name="StoryGraphBoundary"\n')
    (out/'workspace.json').write_text(json.dumps({'source_project':str(source),'isolated_sample':str(project),'isolated_addon_consumer':str(consumer)},indent=2)+'\n')
    godot=[args.godot,'--path',str(project),'--scene','res://tests/Regression.tscn','--verbose']
    if platform.system()=='Darwin':godot+=['-ApplePersistence','NO']
    commands=[
        ('boundary-tests',[sys.executable,str(ROOT/'tools/test_independence.py')],workspace),
        ('verification-tests',[sys.executable,str(ROOT/'tools/test_verification.py')],workspace),
        ('dispatch-benchmark-tests',[sys.executable,str(ROOT/'tools/test_benchmark_dispatch.py')],workspace),
        ('command-generation',['python3',str(ROOT/'tools/test_command_generation.py'),'--godot',args.godot,'--output',str(out/'command-generation')],workspace),
        ('addon-build-debug',['dotnet','build','StoryGraphBoundary.csproj','-v','minimal'],consumer),
        ('addon-build-release',['dotnet','build','StoryGraphBoundary.csproj','-c','ExportRelease','-v','minimal'],consumer),
        ('build-debug',['dotnet','build','SignalHouse.csproj','-v','minimal'],project),
        ('build-release',['dotnet','build','SignalHouse.csproj','-c','ExportRelease','-v','minimal'],project),
        ('import',godot+['--headless','--editor','--quit'],project),
        ('shutdown', [args.godot,'--path',str(project),'--scene','res://tests/ShutdownRegression.tscn','--headless','--verbose'],project),
        *[(f'durable-{stage}',godot+['--headless','--','--sdk-durable-process',stage,str(out/'durable-checkpoint.json')],project) for stage in ('write','crash','restore')],
        *[(f'sample-{stage}',godot+['--headless','--','--sample-recovery',stage,str(out/'playable-quest.json')],project) for stage in ('write','effect','restore')],
        ('runtime',godot+['--headless','--fixed-fps','60','--','--sdk-test'],project),
        ('editor',godot+['--headless','--editor','--','--sdk-test'],project),
        ('live-reload',[sys.executable,str(ROOT/'tools/test_editor_reload.py'),'--godot',args.godot,'--output',str(out/'live-reload')],workspace)]
    results=[]
    for name,command,cwd in commands:
        start=time.monotonic();path=out/(name+'.log')
        try:
            with path.open('w') as log:run=subprocess.run(command,cwd=cwd,stdout=log,stderr=subprocess.STDOUT,timeout=180)
            code=run.returncode
        except subprocess.TimeoutExpired:code=124
        text=path.read_text();diagnostics=engine_diagnostics(text)
        passed=code==0 and not diagnostics and (name not in ('runtime','editor') or 'STORY GRAPH SDK PASSED' in text)
        result=dict(name=name,passed=passed,exit_code=code,checks=sum(line.startswith('PASS ·') for line in text.splitlines()),errors=diagnostics,seconds=round(time.monotonic()-start,2));results.append(result)
        (out/'results.json').write_text(json.dumps(results,indent=2)+'\n');print(json.dumps(result),flush=True)
        if not passed:raise SystemExit('Verification failed; see '+str(path))
    print('Verified independent addon and isolated sample with clean engine shutdowns. Logs: '+str(out))
if __name__=='__main__':main()
