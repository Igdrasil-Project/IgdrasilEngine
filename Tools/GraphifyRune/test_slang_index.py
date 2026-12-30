import json
import shutil
import unittest
from pathlib import Path
from tempfile import TemporaryDirectory
from unittest.mock import patch

import resolution
from graphify_rune import extract
from resolution import read_profiles
from test_graphify_rune import doc


def shader(source, name='Demo', stage='Compute'):
    item = doc(name+'.rune', name, ('Stage', '=', '"""'+source+'"""'))
    item['directives'][0].update(stage=stage, passName='Resolve', valueLine=10)
    return item


class Profiles(unittest.TestCase):
    def test_bad_defines(self):
        with TemporaryDirectory() as folder:
            p = Path(folder)/'bad.json'
            for group in ({'A\nB': 1}, {'A': True}, {'A': 2**31}):
                p.write_text(json.dumps({'all': group}))
                with self.assertRaises(ValueError):
                    read_profiles([p])


@unittest.skipUnless(shutil.which('slangd'), 'Vulkan SDK slangd required')
class CompilerTests(unittest.TestCase):
    def setUp(self):
        tmp = TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.folder = Path(tmp.name)
        cache = patch.object(resolution, 'CACHE', self.folder/'cache')
        cache.start()
        self.addCleanup(cache.stop)

    def analyze(self, docs, profiles=None):
        nodes, edges, issues = extract(docs, [], shutil.which('slangd'), profiles)
        index = {n['id']: n for n in nodes}
        self.assertEqual([], issues)
        return [(index[e['source']]['label'], index[e['target']]['label'],
                 index[e['target']]['source_location'], e.get('shader_variant'))
                for e in edges if e.get('evidence') == 'slangd']

    def test_pass_over_stage_over_common_and_cache(self):
        source = """
#if CHOICE == 3
float Pick() { return 3; }
#elif CHOICE == 2
float Pick() { return 2; }
#else
float Pick() { return 1; }
#endif
float Run() { return Pick(); }
"""
        cfg = self.folder/'settings.json'
        cfg.write_text(json.dumps({'shaderDefines': {'Demo': 'values.json'}}))
        values = self.folder/'values.json'
        profile = {'All': {'CHOICE': 1}, 'Compute': {'CHOICE': 2},
                   'Passes': {'Resolve': {'CHOICE': 3}}}
        for key, line in [('Passes', 'L12'), ('Compute', 'L14'), ('All', 'L16')]:
            values.write_text(json.dumps(profile))
            result = self.analyze([shader(source)], read_profiles([cfg]))
            self.assertEqual([('Run', 'Pick', line)], [item[:3] for item in result])
            with patch('resolution.subprocess.check_output', side_effect=AssertionError('cold cache')):
                self.assertEqual(result, self.analyze([shader(source)], read_profiles([cfg])))
            profile.pop(key)
        self.assertEqual(3, len(list(resolution.CACHE.glob('*.json'))))

    def test_import_changes_and_overloads(self):
        def run(prefix):
            lib = doc('M.runemodule', 'M', ('Stage', '=', '"""'+prefix+'''
float Pick(float x) { return x; }
float Pick(float2 x) { return x.y; }
"""'''))
            main = shader('\nfloat Run() { /*🌏*/ return M::Pick(float2(1)); }')
            main['directives'].append(dict(kind='Import', tokens=['Import', '"M.runemodule"'], line=1))
            return self.analyze([lib, main])
        self.assertEqual('L4', run('')[0][2])
        self.assertEqual('L5', run('\n')[0][2])

    def test_member_and_free_function(self):
        result = self.analyze([shader("""
struct Foo {
    float Value() { return 1; }
}
float Value() { return 0; }
float Run(Foo f) { return Value() + f.Value(); }
""")])
        self.assertEqual({'L12', 'L14'}, {x[2] for x in result if x[0]=='Run'})

    def test_texture_load_is_not_free_call(self):
        result = self.analyze([shader("""
Texture2D<float> T;
float Load() { return 1; }
float Run() { return Load() + T.Load(int3(0)); }
""")])
        self.assertEqual([('Run', 'Load', 'L12', 'default')], result)


if __name__ == '__main__':
    unittest.main()
