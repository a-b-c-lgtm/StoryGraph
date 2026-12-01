#!/usr/bin/env python3
"""Prevent invalid dispatch benchmark comparisons from producing performance claims."""
import json,tempfile,unittest
from pathlib import Path
from benchmark_dispatch import SCENARIOS,summarize

class DispatchComparisonTests(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory();self.addCleanup(self.temp.cleanup);self.root=Path(self.temp.name)
        for label in ('baseline','current'):
            (self.root/label).mkdir()
            for scenario in SCENARIOS:
                for trial in range(2):
                    metric={'batches':32,'operations_per_batch':512,'median_ns_per_operation':100 if label=='baseline' else 80,'p95_ns_per_operation':120 if label=='baseline' else 90,'median_allocated_bytes_per_operation':64,'gen0_collections':1,'gen1_collections':0,'gen2_collections':0}
                    row={'schema':2,'scenario':scenario,'command_ids':['Fixture.Call'],'checks':{'effects_verified':True,'results_consumed':True},'metrics':{'warm':metric}}
                    self.path(label,scenario,trial).write_text(json.dumps(row))
    def path(self,label,scenario='commands',trial=0):return self.root/label/f'{scenario}-{trial}.json'
    def change(self,label,edit,scenario='commands',trial=0):
        path=self.path(label,scenario,trial);row=json.loads(path.read_text());edit(row);path.write_text(json.dumps(row))
    def run_summary(self):summarize(self.root,['baseline','current'],2)
    def test_valid_comparison_reports_per_operation_change(self):
        self.run_summary();comparison=json.loads((self.root/'comparison.json').read_text())
        self.assertAlmostEqual(-20,comparison['commands']['warm']['change_percent'])
        self.assertEqual(64,comparison['queries']['warm']['after']['median_allocated_bytes_per_operation'])
    def test_rejects_failed_correctness_check(self):
        self.change('current',lambda row:row['checks'].update(effects_verified=False))
        with self.assertRaisesRegex(SystemExit,'correctness checks'):self.run_summary()
    def test_rejects_catalog_mismatch(self):
        for scenario in SCENARIOS:
            for trial in range(2):self.change('current',lambda row:row.update(command_ids=['Different.Call']),scenario,trial)
        with self.assertRaisesRegex(SystemExit,'catalogs differ'):self.run_summary()
    def test_rejects_different_batch_sizes_across_builds(self):
        for trial in range(2):self.change('current',lambda row:row['metrics']['warm'].update(operations_per_batch=256),trial=trial)
        with self.assertRaisesRegex(SystemExit,'workload shapes differ'):self.run_summary()
    def test_rejects_different_batches_across_trials(self):
        self.change('current',lambda row:row['metrics']['warm'].update(batches=1))
        with self.assertRaisesRegex(SystemExit,'batch sizes changed'):self.run_summary()
    def test_rejects_old_schema(self):
        self.change('current',lambda row:row.update(schema=1))
        with self.assertRaisesRegex(SystemExit,'fixture or correctness'):self.run_summary()

if __name__=='__main__':unittest.main()
