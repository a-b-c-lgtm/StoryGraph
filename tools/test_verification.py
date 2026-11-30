#!/usr/bin/env python3
"""Protect the verifier's strict engine shutdown/error gate."""
import unittest
from verify import engine_diagnostics
class DiagnosticsTests(unittest.TestCase):
    def test_shutdown_resource_is_an_error(self):
        for line in ('ERROR: 1 resources still in use at exit.', 'ERROR: 2 resources still in use at exit (run with --verbose for details).'):
            self.assertEqual(engine_diagnostics('STORY GRAPH SDK PASSED · 134 checks\n'+line),[line])
    def test_retained_script_details_are_errors(self):
        for line in ('Leaked instance: CSharpScript:123 - Reference count: 1','Resource still in use: res://addons/story_graph/core/StoryPredicate.cs (CSharpScript)'):
            self.assertEqual(engine_diagnostics(line),[line])
    def test_leaked_object_warnings_are_errors(self):
        for line in ('WARNING: 1 ObjectDB instance was leaked at exit (run with `--verbose` for details).','WARNING: 2 ObjectDB instances were leaked at exit.'):
            self.assertEqual(engine_diagnostics(line),[line])
    def test_script_errors_and_ansi_are_errors(self):
        self.assertEqual(engine_diagnostics('\x1b[31mSCRIPT ERROR: example\x1b[0m'),['SCRIPT ERROR: example'])
        self.assertEqual(engine_diagnostics('ERROR: unexpected game error'),['ERROR: unexpected game error'])
    def test_native_crash_banner_is_an_error(self):
        line = 'handle_crash: Program crashed with signal 11'
        self.assertEqual(engine_diagnostics(line), [line])
    def test_assembly_unload_failure_is_an_error(self):
        line=".NET: Failed to unload assemblies. Please check the issue tracker."
        self.assertEqual(engine_diagnostics(line),[line])
    def test_success_and_nonleak_warnings_are_not_errors(self):
        self.assertEqual(engine_diagnostics('STORY GRAPH SDK PASSED · 134 checks\nWARNING: optional fixture warning'),[])
if __name__=='__main__':unittest.main()
