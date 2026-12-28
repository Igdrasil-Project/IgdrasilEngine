import unittest
from pathlib import Path
from tempfile import TemporaryDirectory

from graphify_rune import extract, slang


def doc(path, name, *directives):
    return dict(path=path, outline=[dict(Name=name, Category="Module", Children=[],
                SelectionRange={"Start": {"Line": 0}})], directives=[
                    dict(kind=k, tokens=[k, *args], line=2) for k, *args in directives])


class RuneTests(unittest.TestCase):
    def test_scoped_dependencies_and_contracts(self):
        docs = []
        for root in ("Game/", "Workbench/"):
            docs.extend([
                doc(root+"Lib/M.runemodule", "Lib/M", ("Stage", "=", '"""struct Fog {}"""')),
                doc(root+"Base.runebase", "Base", ("Requires", '"Sample"', "As", '"Lib::M::Fog"'),
                    ("Import", '"Lib/M.runemodule"')),
                doc(root+"Fx/Main.rune", "Main", ("Extends", '"../Base.runebase"'),
                    ("Implements", '"Sample"', "With", '"Lib::M::Fog"', "At", "0"))])
        nodes, edges, issues = extract(docs, [])
        self.assertEqual([], issues)
        paths = {n["id"]: n["source_file"].split("/")[0] for n in nodes}
        self.assertEqual(len(paths), len(nodes))
        self.assertEqual(2, sum(e["relation"] == "implements" for e in edges))
        self.assertEqual(4, sum(e["relation"] == "references" for e in edges))
        for e in edges:
            self.assertEqual(paths[e["source"]], paths[e["target"]])

    def test_unresolved_and_cycle(self):
        docs = [doc("A.rune", "A", ("Import", '"B.rune"'), ("Import", '"missing"')),
                doc("B.rune", "B", ("Import", '"A.rune"'))]
        _, edges, issues = extract(docs, [])
        self.assertEqual(1, len(issues))
        self.assertIn("missing", issues[0])
        self.assertEqual(2, sum(e["relation"] == "imports" for e in edges))

    def test_slang_lines(self):
        code = "// float Ignore() {}\n/*struct Ignore {}*/\nfloat Sample(float x)\n{ return x; }"
        self.assertEqual([("function", "Sample", 2)], list(slang(code)))

    def test_control_flow_is_not_a_function(self):
        self.assertEqual([], list(slang("else if (a) { return; }")))

    def test_stage_owns_slang_definition(self):
        shader = doc("Main.rune", "Main", ("Stage", "=", '"""\nfloat F() { return 1; }"""'))
        shader["directives"][0].update(tokens=["Fragment", "=", '"""\nfloat F() { return 1; }"""'],
                                       valueLine=3)
        shader["outline"][0]["Children"].append(dict(Name="Fragment", Category="Stage",
            SelectionRange={"Start": {"Line": 1}}, Children=[]))
        nodes, edges, _ = extract([shader], [])
        by_label = {n["label"]: n for n in nodes}
        self.assertEqual("L4", by_label["F"]["source_location"])
        self.assertTrue(any(e["source"] == by_label["Fragment"]["id"] and
                            e["target"] == by_label["F"]["id"] for e in edges))

    def test_project_scoped_shader_literals(self):
        with TemporaryDirectory() as tmp:
            docs = []
            for name in ("Demo", "Other"):
                folder = Path(tmp) / name
                folder.mkdir()
                (folder / "Demo.csproj").touch()
                for shader in ("Geometry", "Probe"):
                    docs.append(doc((folder / (shader + ".rune")).as_posix(), shader))
            cs = Path(tmp) / "Demo/Program.cs"
            cs.write_text('ShaderType.GeometryShader => "Geometry",\nLoadShader("Probe");')
            nodes, edges, _ = extract(docs, [dict(id="cs", label="Demo/Program.cs",
                                                   source_file=cs.as_posix())])
            refs = [e["target"] for e in edges if e["source"] == "cs"]
            self.assertEqual([(cs.parent / "Probe.rune").as_posix()],
                             [n["source_file"] for n in nodes if n["id"] in refs])


if __name__ == "__main__":
    unittest.main()

