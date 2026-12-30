import json
import shutil
import subprocess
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

    def test_selective_cache_with_real_rune_sources(self):
        # Every body has one query. The last marker in a projected document
        # identifies the focus body, after its direct and transitive imports.
        core = '''Module "Core"
{
    Source = """
// probe: Core
#if QUALITY == 2
float Pick() { return 2; }
#else
float Pick() { return 1; }
#endif
float SampleCore() { return Pick(); }
"""
}
'''
        wrapper = '''Module "Wrapper"
{
    Import "Core.runemodule"
    Source = """
// probe: Wrapper
float ReadCore() { return Core::SampleCore(); }
"""
}
'''

        def render_pass(name, stage, expr):
            return f'''    Pass "{name}"
    {{
        {stage} = """
// probe: {name}
float Run{name}() {{ return {expr}; }}
"""
    }}
'''

        def write_shader(name, dependency, passes):
            source = f'Shader "{name}"\n{{\n'
            if dependency:
                source += f'    Import "{dependency}.runemodule"\n'
            (self.folder / (name+'.rune')).write_text(source + passes + '}\n')

        module = self.folder/'Core.runemodule'
        module.write_text(core)
        (self.folder/'Wrapper.runemodule').write_text(wrapper)
        write_shader('Direct', 'Core',
                     render_pass('Resolve', 'Compute', 'Core::SampleCore()') +
                     render_pass('Preview', 'Fragment', 'Core::SampleCore()'))
        write_shader('Indirect', 'Wrapper', render_pass('Compose', 'Fragment', 'Wrapper::ReadCore()'))
        write_shader('Other', None, render_pass('Control', 'Compute', 'Independent()').replace(
            'float RunControl', 'float Independent() { return 7; }\nfloat RunControl'))
        paths = sorted(p.name for p in self.folder.glob('*.rune*'))
        dll = Path(__file__).resolve().parent/'bin/Debug/net8.0/GraphifyRune.dll'
        profile = self.folder/'settings.json'
        flags = {'all': {'QUALITY': 1}, 'passes': {'Resolve': {'QUALITY': 1}}}

        settings = {'Direct': flags, 'Indirect': {'all': {'QUALITY': 1}},
                    'Other': {'all': {'QUALITY': 1}}}

        def run(*expected):
            docs = json.loads(subprocess.check_output(
                ['dotnet', dll], input=json.dumps(paths).encode(), cwd=self.folder))
            for item in docs:
                self.assertEqual([], item['diagnostics'], item['path'])
            profile.write_text(json.dumps({'shaderDefines': settings}))
            with patch('resolution.subprocess.check_output', wraps=subprocess.check_output) as compiler:
                edges = self.analyze(docs, read_profiles([profile]))
            sent = []
            for call in compiler.call_args_list:
                for raw in call.kwargs['input'].splitlines():
                    text = json.loads(raw)['text']
                    sent.append(text.rsplit('// probe: ', 1)[1].splitlines()[0])
            self.assertCountEqual(expected, sent)
            self.assertEqual(1, sum(e[:2] == ('RunControl', 'Independent') for e in edges))
            return edges

        affected = ('Core', 'Wrapper', 'Resolve', 'Preview', 'Compose')
        initial = run(*affected, 'Control')
        self.assertEqual(initial, run())
        self.assertEqual(6, len(initial))
        # Change only a module. A definition moves but no caller changes.
        module.write_text(core.replace('float SampleCore()', '\nfloat SampleCore()'))
        edited = run(*affected)
        for caller in ('RunResolve', 'RunPreview', 'ReadCore'):
            self.assertIn((caller, 'SampleCore', 'L10'), [e[:3] for e in initial])
            self.assertIn((caller, 'SampleCore', 'L11'), [e[:3] for e in edited])
        self.assertEqual(edited, run())
        # Change the body without changing the source length or lookup coordinates.
        module.write_text(module.read_text().replace('return 1;', 'return 9;'))
        self.assertEqual(edited, run(*affected))
        # A pass override creates one new module variant. The old variant is
        # still used by Preview and Compose. Other has no Resolve pass.
        flags['passes']['Resolve']['QUALITY'] = 2
        variant = run('Core', 'Resolve')
        self.assertEqual({'L6', 'L8'}, {e[2] for e in variant if e[1] == 'Pick'})
        self.assertTrue(any(e[1] == 'Pick' and e[2] == 'L6' and 'QUALITY=2' in e[3] for e in variant))
        self.assertEqual(variant, run())
        # The pass masks the compute flag. Changing it has no effect on any job.
        flags['compute'] = {'QUALITY': 3}
        self.assertEqual(variant, run())
        # Without the override, the compute flag now reaches Resolve and Core.
        del flags['passes']['Resolve']['QUALITY']
        stage = run('Core', 'Resolve')
        self.assertTrue(any(e[1] == 'Pick' and e[2] == 'L8' and 'QUALITY=3' in e[3] for e in stage))
        flags['passes']['Resolve']['QUALITY'] = 1
        self.assertEqual(edited, run())
        module.write_text(core)
        self.assertEqual(initial, run())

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
