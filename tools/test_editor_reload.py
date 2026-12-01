#!/usr/bin/env python3
"""Exercise real external C# builds in one stock Godot editor; never touches source scenes."""
import argparse,json,shutil,subprocess,sys,tempfile,time
from pathlib import Path
from independence import check_sdk
from package import install
from verify import engine_diagnostics
ROOT=Path(__file__).resolve().parents[1]

def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--godot',required=True);parser.add_argument('--output',type=Path,required=True)
    parser.add_argument('--windowed',action='store_true');parser.add_argument('--framework',choices=('net8.0','net9.0'));args=parser.parse_args()
    problems=check_sdk(ROOT)
    if problems:raise SystemExit('\n'.join(problems))
    out=args.output.resolve();out.mkdir(parents=True,exist_ok=True)
    project=Path(tempfile.mkdtemp(prefix='story-graph-live-reload-'))/'sample'
    shutil.copytree(ROOT/'sample',project,ignore=shutil.ignore_patterns('.git','.godot','bin','obj','*.import'))
    install(project,True)
    (out/'workspace.json').write_text(json.dumps({'isolated_sample':str(project)},indent=2))
    if args.framework:
        csproj=project/'SignalHouse.csproj';csproj.write_text(csproj.read_text().replace('<TargetFramework>net8.0</TargetFramework>','<TargetFramework>'+args.framework+'</TargetFramework>'))
    stamp=project/'ReloadStamp.cs'
    def write_stamp(value):stamp.write_text('using Godot; using System.Linq; using StoryGraphKit; [Tool] public partial class ReloadStamp : Node { public int Build => '+str(value)+'; [StoryCallable("Reload.Round'+str(value)+'", true)] public static int Round() => '+str(value)+'; public bool GeneratedCommandsCurrent => StoryCommandRegistry.Commands.ContainsKey("Reload.Round'+str(value)+'") && StoryCommandRegistry.Commands.Keys.All(id => !id.StartsWith("Reload.Round") || id == "Reload.Round'+str(value)+'"); }\n')
    write_stamp(0)
    def run(name,command):
        with (out/(name+'.log')).open('w') as log:result=subprocess.run(command,cwd=project,stdout=log,stderr=subprocess.STDOUT,timeout=180)
        text=(out/(name+'.log')).read_text()
        if result.returncode or engine_diagnostics(text):raise RuntimeError('Failed '+name+': '+str(engine_diagnostics(text)))
    run('build-initial',['dotnet','build','SignalHouse.csproj','-v','minimal'])
    run('import',[args.godot,'--headless','--editor','--path',str(project),'--import','--quit'])
    probe=project/'addons/reload_probe';probe.mkdir()
    shutil.copy2(ROOT/'tools/reload_probe/plugin.gd',probe/'plugin.gd')
    (probe/'plugin.cfg').write_text('[plugin]\nname="SDK live reload probe"\ndescription="Isolated verification only"\nauthor="StoryGraph"\nversion="1"\nscript="plugin.gd"\n')
    config=project/'project.godot';config.write_text(config.read_text().replace('"res://addons/story_graph/plugin.cfg")','"res://addons/story_graph/plugin.cfg", "res://addons/reload_probe/plugin.cfg")'))
    probe_config=config.read_text()
    state=out/'state.json';last=0;deadline=time.monotonic()+420
    command=[args.godot,'--editor','--path',str(project),'--verbose','--max-fps','60']
    command+=['--windowed','--resolution','1280x800'] if args.windowed else ['--headless']
    command+=['--','--reload-probe',str(state)]
    failure=''
    with (out/'editor.log').open('w') as log:
        process=subprocess.Popen(command,cwd=project,stdout=log,stderr=subprocess.STDOUT)
        try:
            while process.poll() is None and time.monotonic()<deadline:
                if engine_diagnostics((out/'editor.log').read_text()):raise RuntimeError('Editor error; see editor.log.')
                if state.exists():
                    progress=json.loads(state.read_text())
                    if progress['phase']=='ready' and progress['round']>last:
                        last=progress['round'];write_stamp(last)
                        run('build-'+str(last),['dotnet','build','SignalHouse.csproj','-v','minimal'])
                        print('External assembly rebuild '+str(last)+' completed.',flush=True)
                    elif progress['phase']=='failed':raise RuntimeError(progress['message'])
                time.sleep(.2)
            if process.poll() is None:raise RuntimeError('Live reload verification timed out; see editor.log.')
        except Exception as error:failure=str(error)
        finally:
            if process.poll() is None:
                try:process.wait(timeout=3)
                except subprocess.TimeoutExpired:
                    process.terminate()
                    try:process.wait(timeout=5)
                    except subprocess.TimeoutExpired:process.kill();process.wait(timeout=5)
    text=(out/'editor.log').read_text();diagnostics=engine_diagnostics(text)
    progress=json.loads(state.read_text()) if state.exists() else {}
    bad=any(word in text for word in ('Failed to unload assemblies','delegate handle is null','KeyNotFoundException','InvalidCastException'))
    unloads=text.count('Assembly load context unloaded successfully.')
    result={'passed':not failure and unloads==4 and process.returncode==0 and progress.get('phase')=='done' and last==4 and not diagnostics and not bad,'rebuilds':last,'successful_unloads':unloads,'framework':args.framework or 'net8.0','checks':progress.get('checks',0),'errors':diagnostics,'failure':failure,'editor_log':str(out/'editor.log')}
    if result['passed']:
        # Reopen the same project as Godot does after accepting a project reload.
        # Do not explicitly open/select any scene from the second editor process.
        config.write_text(probe_config)
        layout=project/'.godot/editor/editor_layout.cfg'
        layout.write_text('[EditorNode]\nopen_scenes=PackedStringArray("res://scenes/SignalHouse.tscn")\ncurrent_scene="res://scenes/SignalHouse.tscn"\nselected_main_editor_idx=5\n')
        session_state=out/'session-state.json'
        session_command=command[:-3]+['--','--reload-probe',str(session_state),'--restore-session-only']
        try:run('session-restore',session_command)
        except Exception as error:result['passed']=False;result['failure']=str(error)
        progress=json.loads(session_state.read_text()) if session_state.exists() else {}
        result['session_restore']=progress
        result['passed']=result['passed'] and progress.get('phase')=='done'
    (out/'results.json').write_text(json.dumps(result,indent=2)+'\n');print(json.dumps(result),flush=True)
    if not result['passed']:raise SystemExit(1)
if __name__=='__main__':main()
