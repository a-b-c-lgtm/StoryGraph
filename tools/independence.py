#!/usr/bin/env python3
"""Reject dependencies crossing the addon or self-contained sample boundary."""
import re
import xml.etree.ElementTree as ET
from pathlib import Path, PureWindowsPath

IGNORED={'.git','.godot','bin','obj','dist','__pycache__'}
TEXT={'.cs','.gd','.tscn','.tres','.godot','.cfg','.csproj','.props','.targets','.sln'}
RESOURCE=re.compile(r'res://[\w./\\-]+')
MSBUILD_PATHS={'ProjectReference':('Include',),'Reference':('HintPath',),'Compile':('Include','Update'),'Content':('Include','Update'),'None':('Include','Update'),'EmbeddedResource':('Include',),'Analyzer':('Include',),'AdditionalFiles':('Include','Update'),'Import':('Project',)}

def inputs(root):
    return sorted(p for p in root.rglob('*') if not any(s in p.relative_to(root).parts for s in IGNORED))

def errors(root,addon_only=False,paths=None):
    root=Path(root).resolve();issues=[]
    boundary=root/'addons/story_graph' if addon_only else root
    compiler_project=root/'addons/story_graph/build/generator/StoryGraph.Commands.Generator.csproj'
    compiler_dependency=False
    if compiler_project.is_file():
        try:compiler_dependency=any(e.tag.rsplit('}',1)[-1]=='PackageReference' and e.get('Include')=='Microsoft.CodeAnalysis.CSharp' for e in ET.parse(compiler_project).getroot().iter())
        except ET.ParseError:pass  # Report malformed XML in the regular file scan below.
    def issue(path,message):issues.append(f'{path.relative_to(root)}: {message}')
    def local(path,value,base):
        absolute=PureWindowsPath(value).is_absolute() or value.startswith('/')
        value=value.replace('$(MSBuildThisFileDirectory)',str(base)+'/').replace('$(MSBuildProjectDirectory)',str(base)).replace('$(ProjectDir)',str(base)+'/')
        if '$(' in value or '@(' in value or '%(' in value:
            issue(path,'unresolved dependency path; author an explicit in-project path: '+value);return
        if absolute:
            issue(path,'absolute dependency path: '+value);return
        if not (base/value.replace('\\','/')).resolve().is_relative_to(boundary):issue(path,'dependency escapes this project: '+value)
    for path in inputs(boundary) if paths is None else paths:
        if path.is_symlink() and not path.resolve().is_relative_to(boundary):
            issue(path,'symlink escapes this project');continue
        if not path.is_file():continue
        if path.suffix.lower() in {'.dll','.exe','.pck'}:
            issue(path,'opaque binary dependency is not allowed in this source distribution');continue
        if path.suffix not in TEXT:continue
        text=path.read_text(encoding='utf-8')
        if addon_only and path.suffix=='.cs':
            for declared in re.findall(r'\bnamespace\s+([A-Za-z_]\w*(?:\.\w+)*)',text):
                if declared!='StoryGraphKit' and not declared.startswith('StoryGraphKit.'):issue(path,'addon declares a consumer namespace: '+declared)
            for match in re.finditer(r'\busing\s+(?:static\s+)?(?:\w+\s*=\s*)?(?:global::)?([A-Za-z_]\w*(?:\.\w+)*)\s*;',text):
                if match[1].split('.')[0] not in {'Godot','System','StoryGraphKit'} and not (compiler_dependency and path.is_relative_to(root/'addons/story_graph/build/generator') and (match[1]=='Microsoft.CodeAnalysis' or match[1].startswith('Microsoft.CodeAnalysis.'))):issue(path,'undeclared addon namespace dependency: '+match[1])
        if path.suffix=='.cs':
            for namespace in re.findall(r'global::([A-Za-z_]\w*)',text):
                if addon_only and namespace not in {'Godot','System','StoryGraphKit'}:issue(path,'undeclared addon namespace dependency: '+namespace)
            for reflected in re.findall(r'Type\.GetType\(\s*"([^"\n]+)"',text):
                if reflected.split('.')[0] not in {'Godot','System','StoryGraphKit'}:issue(path,'undeclared reflected type dependency: '+reflected)
            if re.search(r'Assembly\.(?:Load|LoadFrom|LoadFile)\(',text):issue(path,'dynamic assembly dependency is not declared by this source package')
        if addon_only and path.name=='StoryAction.cs':
            action_enum=re.search(r'enum ActionKind\s*\{([^}]+)\}',text)
            if not action_enum or set(re.findall(r'\b([A-Za-z_]\w*)\s*(?:=\s*\d+)?\s*(?:,|$)',action_enum[1]))!={'SetFact','Wait','CallCommand'}:issue(path,'core actions must remain game-neutral; register consumer command providers')
        if addon_only and path.name=='StorySession.cs':
            properties=set(re.findall(r'\[Export(?:\([^\n]*\))?\]\s*public[^\n{]*?\s(\w+)\s*\{',text))
            allowed={'Adapter','PersistentState','Scope','Bindings','Services','CommandProviders','View','ConversationScene','ConversationParent','PresentationContext'}
            if not properties<=allowed:issue(path,'consumer-specific host properties are forbidden: '+', '.join(sorted(properties-allowed)))
        for ref in RESOURCE.findall(text):
            relative=ref.removeprefix('res://').replace('\\','/')
            target=(root/relative).resolve()
            # Canonical addon sits under an SDK root; project resource paths
            # must still stay in addons/story_graph, never SDK/sample content.
            if addon_only:
                allowed=root/'addons/story_graph'
                if not target.is_relative_to(allowed):issue(path,'addon resource dependency leaves addons/story_graph: '+ref);continue
            if not target.is_relative_to(root):issue(path,'resource dependency escapes this project: '+ref);continue
            if Path(relative).suffix and not target.exists():issue(path,'missing resource dependency: '+ref)
        if path.suffix in {'.csproj','.props','.targets'}:
            try:tree=ET.fromstring(text)
            except ET.ParseError as exc:issue(path,'invalid MSBuild XML: '+str(exc));continue
            for element in tree.iter():
                tag=element.tag.rsplit('}',1)[-1]
                if tag=='Reference' and ('/' in element.get('Include','') or '\\' in element.get('Include','')):local(path,element.get('Include',''),path.parent)
                for attribute in MSBUILD_PATHS.get(tag,()):
                    if tag=='Reference':
                        values=[e.text or '' for e in element if e.tag.rsplit('}',1)[-1]=='HintPath']
                    else:values=[element.get(attribute,'')]
                    for value in values:
                        for entry in filter(None,(v.strip() for v in value.split(';'))):local(path,entry,path.parent)
    return issues

def check_sdk(sdk):
    sdk=Path(sdk).resolve();addon=sdk/'addons/story_graph'
    # Scope scans to owned source rather than SDK tools/docs, which describe
    # the policy and deliberately contain negative dependency test fixtures.
    issues=[]
    if not addon.is_dir():issues.append('Missing canonical addon directory.')
    else:
        # Resolve res:// against SDK root while inspecting only addon files.
        issues.extend(errors(sdk,addon_only=True))
    build_files=[p for p in sdk.iterdir() if p.is_file() and p.suffix in {'.csproj','.props','.targets'}]
    issues.extend(errors(sdk,paths=build_files))
    sample=sdk/'sample'
    if not (sample/'project.godot').is_file():issues.append('Missing self-contained sample/project.godot.')
    else:issues.extend('sample/'+e for e in errors(sample))
    return issues

if __name__=='__main__':
    import argparse
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('sdk',nargs='?',type=Path,default=Path(__file__).resolve().parents[1]);args=parser.parse_args()
    found=check_sdk(args.sdk)
    if found:raise SystemExit('Story Graph independence check failed:\n'+'\n'.join(found))
    print('Story Graph independence check passed.')
