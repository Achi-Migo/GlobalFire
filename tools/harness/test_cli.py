import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch
from . import capture, __main__ as cli


class Tests(unittest.TestCase):
    def test_coords(self):
        line = 'VISUAL_INPUT unitX=10 unitY=20 trainX=45 trainY=99 mapX=998 mapY=123'
        self.assertEqual(capture.points(line,1280,720)['unit'], (10,20))
        with self.assertRaises(ValueError):
            capture.points(line,998,720)

    def test_actions(self):
        capture.check_action('train','VISUAL_ACTION kind=train before=800 after=740')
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
