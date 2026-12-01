#!/usr/bin/env python3
"""Verify generated dispatch, build diagnostics and removal in an isolated consumer."""
import argparse,json,shutil,subprocess,tempfile,time
from pathlib import Path
from package import ROOT,install
from verify import engine_diagnostics

def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--godot',default='godot');parser.add_argument('--output',type=Path,required=True);args=parser.parse_args()
    out=args.output.resolve();out.mkdir(parents=True,exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='sg-command-generation-') as work:
        project=Path(work)/'sample'
        shutil.copytree(ROOT/'sample',project,ignore=shutil.ignore_patterns('.godot','bin','obj','*.import'))
        install(project,False)
        shutil.copy2(ROOT/'tools/command_generation/CommandGenerationFixture.cs',project/'tests/CommandGenerationFixture.cs')
        (project/'tests/CommandGenerationFixture.tscn').write_text('[gd_scene format=3]\n[ext_resource type="Script" path="res://tests/CommandGenerationFixture.cs" id="1"]\n[node name="Fixture" type="Node"]\nscript = ExtResource("1")\n')
        generated=Path(work)/'generated'
        build=['dotnet','build','SignalHouse.csproj','-v','minimal','-p:UseSharedCompilation=false','-p:EmitCompilerGeneratedFiles=true',f'-p:CompilerGeneratedFilesOutputPath={generated}']
        results=[]
        def run(name,command,expected=None,engine=False):
            start=time.monotonic();result=subprocess.run(command,cwd=project,capture_output=True,text=True,timeout=180)
            text=result.stdout+result.stderr;(out/(name+'.log')).write_text(text)
            passed=(result.returncode==0 if expected is None else result.returncode!=0 and expected in text) and (not engine or not engine_diagnostics(text))
            results.append(dict(name=name,passed=passed,seconds=round(time.monotonic()-start,2),checks=sum(line.startswith('PASS ·') for line in text.splitlines())))
            (out/'results.json').write_text(json.dumps(results,indent=2)+'\n');print(json.dumps(results[-1]),flush=True)
            if not passed:raise SystemExit('Command generation verification failed: '+str(out/(name+'.log')))
            return text
        run('build',build)
        source=next(generated.rglob('StoryGraph.Commands.g.cs')).read_text()
        if any(token in source for token in ('System.Reflection','MethodInfo','GetTypes(','.GetProperty(')):raise SystemExit('Generated dispatch uses reflection')
        (out/'generated-catalog.cs.txt').write_text(source)
        run('import',[args.godot,'--headless','--editor','--path',str(project),'--import','--quit'],engine=True)
        runtime=run('runtime',[args.godot,'--headless','--path',str(project),'res://tests/CommandGenerationFixture.tscn'],engine=True)
        if 'COMMAND GENERATION PASSED' not in runtime:raise SystemExit('Fixture did not finish')
        cases={
            'empty-id':('[StoryCallable("")] public void Broken() {}','SGCMD001'),
            'duplicate-id':('[StoryCallable("Generated.Sync")] public void Broken() {}','SGCMD002'),
            'generic-method':('[StoryCallable("Broken")] public void Broken<T>() {}','SGCMD003'),
            'ref-parameter':('[StoryCallable("Broken")] public void Broken(ref int value) {}','SGCMD003'),
            'out-parameter':('[StoryCallable("Broken")] public void Broken(out int value) { value=0; }','SGCMD003'),
            'void-query':('[StoryCallable("Broken",true)] public void Broken() {}','SGCMD004'),
            'async-query':('[StoryCallable("Broken",true)] public Task<int> Broken() => Task.FromResult(1);','SGCMD004'),
            'value-task':('[StoryCallable("Broken")] public ValueTask Broken() => default;','SGCMD003'),
            'generic-value-task':('[StoryCallable("Broken")] public ValueTask<int> Broken() => default;','SGCMD003'),
            'async-void':('[StoryCallable("Broken")] public async void Broken() { await Task.Yield(); }','SGCMD003'),
            'private-method':('[StoryCallable("Broken")] void Broken() {}','SGCMD005'),
            'unsupported-parameter':('[StoryCallable("Broken")] public void Broken(DateTime value) {}','SGCMD006'),
        }
        invalid=project/'tests/InvalidCommands.cs'
        for name,(method,diagnostic) in cases.items():
            invalid.write_text('using System; using System.Threading.Tasks; using Godot; using StoryGraphKit; public partial class InvalidCommands : RefCounted { '+method+' }')
            run(name,build+['--no-restore'],expected=diagnostic)
        invalid.write_text('using StoryGraphKit; class HiddenOuter { private class Hidden { [StoryCallable("Hidden")] public static void Broken() {} } }')
        run('private-provider',build+['--no-restore'],expected='SGCMD005')
        invalid.write_text('using StoryGraphKit; file class FileLocal { [StoryCallable("FileLocal")] public static void Broken() {} }')
        run('file-local-provider',build+['--no-restore'],expected='SGCMD005')
        invalid.write_text('using StoryGraphKit; public class Generic<T> { [StoryCallable("Generic")] public static void Broken() {} }')
        run('generic-provider',build+['--no-restore'],expected='SGCMD003')
        invalid.write_text('using StoryGraphKit; public class Plain { [StoryCallable("Plain")] public void Broken() {} }')
        run('non-godot-provider',build+['--no-restore'],expected='SGCMD003')
        invalid.write_text('using StoryGraphKit; public class TemporaryCommand { [StoryCallable("Temporary")] public static void Command() {} }')
        run('incremental-add',build+['--no-restore'])
        if '"Temporary"' not in next(generated.rglob('StoryGraph.Commands.g.cs')).read_text():raise SystemExit('Added command missing')
        invalid.unlink();run('incremental-remove',build+['--no-restore'])
        if '"Temporary"' in next(generated.rglob('StoryGraph.Commands.g.cs')).read_text():raise SystemExit('Removed command survived rebuild')
        csproj=project/'SignalHouse.csproj';csproj.write_text(csproj.read_text().replace('  <Import Project="addons/story_graph/build/StoryGraph.Commands.targets" />',''))
        run('missing-import',build+['--no-restore'],expected='CS8795')
    print('Verified generated direct calls, compatibility, diagnostics and incremental removal.',flush=True)

if __name__=='__main__':main()
