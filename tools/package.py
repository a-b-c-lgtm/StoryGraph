#!/usr/bin/env python3
"""Reproducible source-addon/standalone archives, dependency audit and verified installation."""
import argparse, hashlib, json, re, shutil, zipfile
from independence import check_sdk
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
ADDON=ROOT/'addons/story_graph'
VERSION='0.12.0'
def files(root):
    return sorted(p for p in root.rglob('*') if p.is_file() and not any(s in p.relative_to(root).parts for s in ('.git','.godot','bin','obj','dist','__pycache__','.idea')) and p.suffix not in ('.import','.pyc') and p.name not in ('package.json','.DS_Store'))
def digest(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def manifest():return {'name':'Story Graph','version':VERSION,'distribution':'Godot .NET source addon','files':{str(p.relative_to(ADDON)):digest(p) for p in files(ADDON)}}
def audit():
    errors=check_sdk(ROOT)
    for project,paths in ((ROOT,files(ADDON)),(ROOT/'sample',files(ROOT/'sample'))):
        for p in paths:
            if p.suffix not in ('.cs','.tscn','.tres','.godot','.cfg'):continue
            for ref in re.findall(r'res://[\w./-]+',p.read_text()):
                # Directory roots and code-constructed paths are resolved at runtime.
                if Path(ref).suffix and not (project/ref.removeprefix('res://')).exists():errors.append(f'{p.relative_to(ROOT)}: missing {ref}')
    if errors:raise SystemExit('\n'.join(errors))
    return manifest()
def zip_write(z,name,data):
    item=zipfile.ZipInfo(name,date_time=(1980,1,1,0,0,0));item.compress_type=zipfile.ZIP_DEFLATED;item.external_attr=0o100644<<16;z.writestr(item,data)
def build(output):
    data=audit();check(ROOT/'sample');output.mkdir(parents=True,exist_ok=True)
    for label,paths,base in [('addon',files(ADDON),ROOT),('sample',files(ROOT/'sample'),ROOT/'sample'),('standalone',files(ROOT),ROOT)]:
        path=output/f'story-graph-{VERSION}-{label}.zip'
        with zipfile.ZipFile(path,'w') as archive:
            for p in paths:zip_write(archive,str(p.relative_to(base)),p.read_bytes())
            zip_write(archive,('sample/' if label=='standalone' else '')+'addons/story_graph/package.json',json.dumps(data,indent=2,sort_keys=True)+'\n')
            if label=='standalone':zip_write(archive,'addons/story_graph/package.json',json.dumps(data,indent=2,sort_keys=True)+'\n')
        print(f'{path}  sha256={digest(path)}')
BUILD_IMPORT='addons/story_graph/build/StoryGraph.Commands.targets'
def consumer_project(project):
    projects=sorted(project.glob('*.csproj'))
    if len(projects)!=1:raise SystemExit('Expected exactly one root C# project for the StoryGraph build import.')
    return projects[0]
def ensure_build_import(project):
    path=consumer_project(project);text=path.read_text()
    import xml.etree.ElementTree as ET
    if any(e.tag.rsplit('}',1)[-1]=='Import' and e.get('Project','').replace('\\','/')==BUILD_IMPORT for e in ET.fromstring(text).iter()):return
    if text.count('</Project>')!=1:raise SystemExit('Cannot add StoryGraph build import to '+str(path))
    path.write_text(text.replace('</Project>',f'  <Import Project="{BUILD_IMPORT}" />\n</Project>'))
def check_build_import(project):
    import xml.etree.ElementTree as ET
    if not any(e.tag.rsplit('}',1)[-1]=='Import' and e.get('Project','').replace('\\','/')==BUILD_IMPORT for e in ET.parse(consumer_project(project)).getroot().iter()):
        raise SystemExit('Missing StoryGraph command generator build import; run the package installer.')
def check(project):
    target=project/'addons/story_graph';expected=audit();installed=json.loads((target/'package.json').read_text())
    if installed!=expected:raise SystemExit('Installed package manifest differs from source. Rebuild and install.')
    for name,sha in expected['files'].items():
        p=target/name
        if not p.exists() or digest(p)!=sha:raise SystemExit('Installed addon differs: '+name)
    extras={str(p.relative_to(target)) for p in files(target)}-set(expected['files'])
    if extras:raise SystemExit('Unexpected installed addon files: '+', '.join(sorted(extras)))
    check_build_import(project)
    print(f'Verified Story Graph {VERSION}: {len(expected["files"])} installed files match the canonical package.')
def install(project,force):
    target=project/'addons/story_graph';data=audit()
    consumer_project(project)
    if target.exists() and not force:
        old=target/'package.json'
        if not old.exists():raise SystemExit('Existing untracked addon; inspect it and pass --force to replace.')
        for name,sha in json.loads(old.read_text())['files'].items():
            p=target/name
            if p.exists() and digest(p)!=sha:raise SystemExit('Locally edited addon: '+name+'; preserve edits before --force.')
    if target.resolve()==ADDON.resolve():raise SystemExit('Cannot install over the canonical source.')
    if target.exists():shutil.rmtree(target)
    target.mkdir(parents=True)
    for p in files(ADDON):
        dest=target/p.relative_to(ADDON);dest.parent.mkdir(parents=True,exist_ok=True);shutil.copy2(p,dest)
    (target/'package.json').write_text(json.dumps(data,indent=2,sort_keys=True)+'\n');ensure_build_import(project);check(project)
if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__);sub=parser.add_subparsers(dest='command',required=True)
    b=sub.add_parser('build');b.add_argument('--output',type=Path,default=ROOT/'dist')
    i=sub.add_parser('install');i.add_argument('project',type=Path);i.add_argument('--force',action='store_true')
    c=sub.add_parser('check');c.add_argument('project',type=Path)
    sub.add_parser('audit');args=parser.parse_args()
    if args.command=='build':build(args.output.resolve())
    elif args.command=='install':install(args.project.resolve(),args.force)
    elif args.command=='check':check(args.project.resolve())
    else:print(json.dumps(audit(),indent=2,sort_keys=True))
