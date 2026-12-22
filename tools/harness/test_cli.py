import json
import shutil
import tempfile
import unittest
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch
from . import capture, golden, __main__ as cli, visual_gate


class Tests(unittest.TestCase):
    def test_coords(self):
        line = 'VISUAL_INPUT unitX=10 unitY=20 trainX=45 trainY=99 mapX=998 mapY=123'
        self.assertEqual(capture.points(line,1280,720)['unit'], (10,20))
        with self.assertRaises(ValueError):
            capture.points(line,998,720)

    def test_actions(self):
        capture.check_action('train','VISUAL_ACTION kind=train before=800 after=749')
        with self.assertRaises(ValueError):
            capture.check_action('train','VISUAL_ACTION kind=train before=800 after=800')
        with self.assertRaises(ValueError):
            capture.validate('UnityException: main thread only')

    @patch.object(capture,'command',side_effect=['','1280x720 1'])
    def test_blank(self, _):
        with self.assertRaises(ValueError):
            capture.screenshot(Path('ignored.png'),'1280x720')

    @patch.object(cli, 'runtime_id', return_value={'dll':'ok'})
    def test_integrity(self, _):
        with tempfile.TemporaryDirectory() as d:
            p = Path(d)/'evidence'
            p.write_text('initial')
            entry = {'ok':True,'player':cli.runtime_id(),'hashes':{str(p):cli.sha(p)}}
            records = {'net':entry, 'build':entry}
            with self.assertRaises(ValueError):
                cli.verify(records)
            records.update({'capture/1280x720/'+scene:entry for scene in capture.SCENES})
            cli.verify(records)
            p.write_text('changed')
            with self.assertRaises(ValueError):
                cli.verify(records)

    def test_dependency_cycle(self):
        with patch('pathlib.Path.read_text',return_value='{"tasks":[{"id":"X","dependsOn":["X"]}]}'):
            with self.assertRaises(ValueError):
                cli.manifest()

    def test_visual_contract_live_repo_passes(self):
        msg = visual_gate.verify_visual_contract(cli.ROOT)
        self.assertIn('视觉防漂移契约通过', msg)

    def test_visual_contract_rejects_drift_violations(self):
        with tempfile.TemporaryDirectory() as d:
            tmp = Path(d)
            shutil.copytree(cli.ROOT / 'harness', tmp / 'harness')
            (tmp / 'Assets/Data').mkdir(parents=True)
            shutil.copy2(cli.ROOT / 'Assets/Data/units.json', tmp / 'Assets/Data/units.json')

            # Baseline copy must pass
            visual_gate.verify_visual_contract(tmp)

            contract_path = tmp / 'harness/visual-contract.json'
            base = json.loads(contract_path.read_text(encoding='utf-8'))

            # 1) Turning off commercialRedesignApproved / productForm / packAssetsPlaceholderOnly must fail
            bad1 = json.loads(json.dumps(base))
            bad1['doctrine']['commercialRedesignApproved'] = False
            contract_path.write_text(json.dumps(bad1, ensure_ascii=False), encoding='utf-8')
            with self.assertRaises(ValueError):
                visual_gate.verify_visual_contract(tmp)

            bad1b = json.loads(json.dumps(base))
            bad1b['doctrine']['productForm'] = '3d-free-camera'
            contract_path.write_text(json.dumps(bad1b, ensure_ascii=False), encoding='utf-8')
            with self.assertRaises(ValueError):
                visual_gate.verify_visual_contract(tmp)

            bad1c = json.loads(json.dumps(base))
            bad1c['doctrine']['packAssetsPlaceholderOnly'] = False
            contract_path.write_text(json.dumps(bad1c, ensure_ascii=False), encoding='utf-8')
            with self.assertRaises(ValueError):
                visual_gate.verify_visual_contract(tmp)

            # 2) Marking a unit ceo_approved without sideBySideEvidence must fail
            bad2 = json.loads(json.dumps(base))
            bad2['unitInvariants'][0]['remasterStatus'] = 'ceo_approved'
            bad2['unitInvariants'][0]['sideBySideEvidence'] = None
            contract_path.write_text(json.dumps(bad2, ensure_ascii=False), encoding='utf-8')
            with self.assertRaises(ValueError):
                visual_gate.verify_visual_contract(tmp)

            # 3) Missing a unit from Assets/Data/units.json must fail
            bad3 = json.loads(json.dumps(base))
            bad3['unitInvariants'] = [u for u in bad3['unitInvariants'] if u.get('gameUnitId') != 'tank']
            contract_path.write_text(json.dumps(bad3, ensure_ascii=False), encoding='utf-8')
            with self.assertRaises(ValueError):
                visual_gate.verify_visual_contract(tmp)

            # 4) Tampering an original RA2 anchor image must fail SHA-256 check
            contract_path.write_text(json.dumps(base, ensure_ascii=False), encoding='utf-8')
            (tmp / 'harness/visual-anchors/ra2_originals/rhino_tank.png').write_bytes(b'tampered')
            with self.assertRaises(ValueError):
                visual_gate.verify_visual_contract(tmp)

    def test_golden_registry_live_repo_passes(self):
        self.assertIn('golden 基线完整', golden.verify_registry(cli.ROOT))

    def test_golden_rejects_tampered_locked_image(self):
        with tempfile.TemporaryDirectory() as d:
            tmp = Path(d)
            shutil.copytree(cli.ROOT / 'harness', tmp / 'harness')
            golden.verify_registry(tmp)
            entry = json.loads((tmp / 'harness/visual-golden/golden.json').read_text())['entries'][0]
            (tmp / entry['path']).write_bytes(b'tampered')
            with self.assertRaises(ValueError):
                golden.verify_registry(tmp)

    def test_golden_rejects_broken_doctrine_and_thresholds(self):
        with tempfile.TemporaryDirectory() as d:
            tmp = Path(d)
            shutil.copytree(cli.ROOT / 'harness', tmp / 'harness')
            path = tmp / 'harness/visual-golden/golden.json'
            base = json.loads(path.read_text(encoding='utf-8'))
            bad = json.loads(json.dumps(base))
            bad['doctrine']['previewMustBeRealRender'] = False
            path.write_text(json.dumps(bad, ensure_ascii=False), encoding='utf-8')
            with self.assertRaises(ValueError):
                golden.verify_registry(tmp)
            bad = json.loads(json.dumps(base))
            bad['entries'][0]['thresholds']['ssimMin'] = 1.5
            path.write_text(json.dumps(bad, ensure_ascii=False), encoding='utf-8')
            with self.assertRaises(ValueError):
                golden.verify_registry(tmp)

    def test_golden_metric_parsing(self):
        with patch.object(golden.sp, 'run', return_value=SimpleNamespace(stderr='470.386 (0.00717763)', stdout='')):
            self.assertAlmostEqual(golden.metric('a', 'b', 'RMSE'), 0.00717763)
        with patch.object(golden.sp, 'run', return_value=SimpleNamespace(stderr='0.99833', stdout='')):
            self.assertAlmostEqual(golden.metric('a', 'b', 'SSIM'), 0.99833)
