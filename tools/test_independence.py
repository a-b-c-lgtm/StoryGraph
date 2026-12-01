#!/usr/bin/env python3
"""Negative fixtures prove the package boundary fails closed on regressions."""
import shutil
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from independence import check_sdk

class IndependenceTests(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory(prefix='story-boundary-test-');self.addCleanup(self.temp.cleanup)
        self.root=Path(self.temp.name)/'sdk'
        self.write('addons/story_graph/Plugin.cs','using Godot; using System; namespace StoryGraphKit;')
        self.write('sample/project.godot','config_version=5')
        self.write('sample/Sample.csproj','<Project Sdk="Godot.NET.Sdk/4.7.2"/>')
    def write(self,path,text):
        p=self.root/path;p.parent.mkdir(parents=True,exist_ok=True);p.write_text(text);return p
    def reject(self):self.assertTrue(check_sdk(self.root),'Dependency regression was accepted')
    def test_self_contained_package_passes(self):self.assertEqual([],check_sdk(self.root))
    def test_declared_compiler_tooling_passes(self):
        self.write('addons/story_graph/build/generator/StoryGraph.Commands.Generator.csproj','<Project><ItemGroup><PackageReference Include="Microsoft.CodeAnalysis.CSharp" Version="4.8.0" /></ItemGroup></Project>')
        self.write('addons/story_graph/build/generator/Generator.cs','using Microsoft.CodeAnalysis; namespace StoryGraphKit.Generators;')
        self.assertEqual([],check_sdk(self.root))
    def test_compiler_dependency_cannot_leak_into_runtime(self):
        self.write('addons/story_graph/build/generator/StoryGraph.Commands.Generator.csproj','<Project><ItemGroup><PackageReference Include="Microsoft.CodeAnalysis.CSharp" Version="4.8.0" /></ItemGroup></Project>')
        self.write('addons/story_graph/Runtime.cs','using Microsoft.CodeAnalysis;')
        self.reject()
    def test_compiler_tooling_requires_declared_dependency(self):
        self.write('addons/story_graph/build/generator/Generator.cs','using Microsoft.CodeAnalysis;')
        self.reject()
    def test_compiler_tooling_still_rejects_consumer_dependencies(self):
        self.write('addons/story_graph/build/generator/Generator.cs','using ForeignGame.Story;')
        self.reject()
    def test_external_generator_input(self):
        self.write('sample/Sample.csproj','<Project><ItemGroup><AdditionalFiles Include="../../Game/Commands.json"/></ItemGroup></Project>')
        self.reject()
    def test_external_analyzer_path(self):
        self.write('sample/Sample.csproj','<Project><ItemGroup><Analyzer Include="../../Game/Generator.dll"/></ItemGroup></Project>')
        self.reject()
    def test_game_namespace(self):self.write('addons/story_graph/Plugin.cs','using ForeignGame.Story;');self.reject()
    def test_qualified_game_type_without_using(self):self.write('addons/story_graph/Plugin.cs','class X { global::ForeignGame.Story.Actor actor; }');self.reject()
    def test_reflected_game_type(self):self.write('sample/Adapter.cs','Type.GetType("ForeignGame.Story.Actor, ForeignGame");');self.reject()
    def test_addon_cannot_copy_a_consumer_namespace(self):
        self.write('addons/story_graph/Plugin.cs','namespace ForeignGame { class Rules {} }');self.reject()
    def test_core_action_cannot_add_game_features(self):
        self.write('addons/story_graph/StoryAction.cs','enum ActionKind {SetFact,Wait,CallCommand,GiveCoins}');self.reject()
    def test_host_cannot_add_game_configuration(self):
        self.write('addons/story_graph/StorySession.cs','class StorySession { [Export] public int EconomyBalance {get;set;} }');self.reject()
    def test_other_game_namespace(self):self.write('addons/story_graph/Plugin.cs','using AnotherGame.Inventory;');self.reject()
    def test_addon_cannot_use_sample_asset_even_when_it_exists(self):
        self.write('sample/Portrait.svg','<svg/>');self.write('addons/story_graph/Plugin.cs','GD.Load("res://sample/Portrait.svg");');self.reject()
    def test_existing_game_asset_under_sdk_root_is_still_forbidden(self):
        self.write('game/Data.tres','[resource]');self.write('addons/story_graph/Plugin.cs','GD.Load("res://game/Data.tres");');self.reject()
    def test_resource_directory_dependency(self):self.write('addons/story_graph/Plugin.cs','DirAccess.Open("res://game/");');self.reject()
    def test_missing_sample_resource(self):self.write('sample/Scene.tscn','path="res://missing.tres"');self.reject()
    def test_parent_resource_escape(self):self.write('sample/Scene.tscn','path="res://../game/Data.tres"');self.reject()
    def test_project_reference_escape(self):self.write('sample/Sample.csproj','<Project><ItemGroup><ProjectReference Include="../../Game/Game.csproj"/></ItemGroup></Project>');self.reject()
    def test_external_compile_input(self):self.write('sample/Sample.csproj','<Project><ItemGroup><Compile Include="../../Game/Controller.cs"/></ItemGroup></Project>');self.reject()
    def test_assembly_hint_escape(self):self.write('sample/Sample.csproj','<Project><ItemGroup><Reference Include="External"><HintPath>../../Game/External.dll</HintPath></Reference></ItemGroup></Project>');self.reject()
    def test_import_escape(self):self.write('sample/Build.targets','<Project><Import Project="../../Game/Build.props"/></Project>');self.reject()
    def test_unresolved_msbuild_dependency(self):self.write('sample/Sample.csproj','<Project><ItemGroup><Compile Include="$(GameRoot)/Controller.cs"/></ItemGroup></Project>');self.reject()
    def test_absolute_dependency(self):self.write('sample/Build.props','<Project><Import Project="C:\\Game\\Build.props"/></Project>');self.reject()
    def test_external_symlink(self):
        outside=Path(self.temp.name)/'Outside.cs';outside.write_text('using Godot;')
        (self.root/'sample/Linked.cs').symlink_to(outside);self.reject()
    def test_hidden_binary_dependency(self):
        (self.root/'sample/Library.dll').write_bytes(b'opaque');self.reject()
    def test_entry_points_reject_game_dependency_before_work(self):
        tools=self.root/'tools';tools.mkdir()
        for name in ('package.py','independence.py','verify.py'):
            shutil.copy2(Path(__file__).with_name(name),tools/name)
        self.write('addons/story_graph/Plugin.cs','using ForeignGame.Story;')
        target=Path(self.temp.name)/'consumer'
        commands=[['package.py','audit'],['package.py','build'],['package.py','install',str(target)],['package.py','check',str(target)],['verify.py','--godot','must-not-be-invoked']]
        for command in commands:
            with self.subTest(command=command):
                result=subprocess.run([sys.executable,str(tools/command[0]),*command[1:]],capture_output=True,text=True,timeout=10)
                self.assertNotEqual(0,result.returncode)
                self.assertIn('undeclared addon namespace dependency',result.stdout+result.stderr)
        self.assertFalse(target.exists(),'Rejected installation must not mutate the consumer')
    def test_owned_resource_and_msbuild_path_pass(self):
        self.write('sample/Owned.cs','using Godot;');self.write('sample/Local.props','<Project/>')
        self.write('sample/Sample.csproj','<Project><Import Project="$(MSBuildThisFileDirectory)Local.props"/></Project>')
        self.write('addons/story_graph/View.tscn','[gd_scene format=3]')
        self.write('addons/story_graph/Plugin.cs','using Godot; GD.Load("res://addons/story_graph/View.tscn");')
        self.assertEqual([],check_sdk(self.root))

if __name__=='__main__':unittest.main()
