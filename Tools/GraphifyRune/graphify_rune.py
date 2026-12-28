"""Add Rune sources to a Graphify node-link graph. Run from the repository root."""
import base64
import hashlib
import json
from functools import lru_cache
import posixpath
import re
import shutil
import subprocess
import sys
from uuid import uuid4
from collections import Counter, defaultdict
from pathlib import Path
from tempfile import TemporaryDirectory

TOOL = Path(__file__).resolve().parent
OUT = Path("graphify-out")
EXTENSIONS = (".rune", ".runebase", ".runemodule")


def parse():
    paths = subprocess.check_output([
        "git", "ls-files", "-z", "--cached", "--others", "--exclude-standard",
        "--", *("*" + ext for ext in EXTENSIONS)
    ]).decode().split("\0")
    paths = sorted({p for p in paths if p and Path(p).is_file()})
    if not paths:
        raise ValueError("No Rune files found. Run from the Git root.")
    subprocess.run(["dotnet", "build", TOOL, "-v:q"], check=True)
    data = subprocess.check_output(
        ["dotnet", TOOL / "bin/Debug/net8.0/GraphifyRune.dll"],
        input=json.dumps(paths).encode())
    docs = json.loads(data)
    for doc in docs:
        if doc["diagnostics"]:
            raise ValueError(f"{doc['path']}: {doc['diagnostics']}")
    return docs


# Rune treats embedded Slang as a token. Only index explicit definitions.
DECL = re.compile(
    r"(?m)^[ \t]*(?:(struct|interface|enum)\s+(\w+)|"
    r"(?:(?:static|inline|public|private|export|precise)\s+)*"
    r"[\w:<>]+\s+(\w+)\s*\([^;{}]*\)\s*(?::\s*\w+\s*)?\{)")


def slang(text):
    text = re.sub(r'//[^\n]*|/\*.*?\*/|"(?:\\.|[^"\\])*"',
                  lambda m: "\n" * m[0].count("\n"), text, flags=re.S)
    for m in DECL.finditer(text):
        if m[3] in {"if", "while", "for", "switch"}:
            continue
        yield m[1] or "function", m[2] or m[3], text.count("\n", 0, m.start())


def extract(docs, base):
    nodes, edges, issues = {}, [], []
    files, symbols, dependencies = {}, defaultdict(list), defaultdict(list)
    stages = {}
    contracts, parents = {}, {}

    def edge(src, dst, rel, path, line, inferred=False):
        edges.append(dict(source=src, target=dst, relation=rel, source_file=path,
                          source_location=f"L{line}", weight=1.0, _origin="rune",
                          confidence="INFERRED" if inferred else "EXTRACTED",
                          confidence_score=0.85 if inferred else 1.0))

    def add(path, parent, kind, name, line):
        stem = parent or "rune_" + re.sub(r"\W", "_", path.casefold())
        key = stem if not parent else stem + "_" + re.sub(r"\W", "_", (kind+"_"+name).casefold())
        ident = key
        i = 1
        while ident in nodes:
            i += 1
            ident = f"{key}_{i}"
        nodes[ident] = dict(id=ident, label=name, file_type="code", source_file=path,
                            source_location=f"L{line}", _origin="rune", norm_label=name.casefold(),
                            metadata={"kind": kind})
        if kind == "Slang function":
            nodes[ident]["_callable"] = True
        if parent:
            edge(parent, ident, "contains", path, line)
        return ident

    def outline(path, parent, items):
        for item in items:
            line = item["SelectionRange"]["Start"]["Line"] + 1
            child = add(path, parent, item["Category"], item["Name"], line)
            if item["Category"] == "Stage":
                stages[path, line, item["Name"]] = child
            outline(path, child, item["Children"])

    for doc in docs:
        path = doc["path"]
        fid = files[path] = add(path, None, "File", Path(path).name, 1)
        outline(path, fid, doc["outline"])
        if not doc["outline"]:
            issues.append(f"{path}: no shader or module declaration")
            continue
        module = doc["outline"][0]["Name"].replace("/", "::")
        for entry in doc["directives"]:
            kind, tokens, line = entry["kind"], entry["tokens"], entry["line"]
            if kind == "Stage":
                if tokens[-1].startswith('"""'):
                    for category, name, offset in slang(tokens[-1][3:-3]):
                        owner = stages.get((path, line, tokens[0]), fid)
                        symbol = add(path, owner, "Slang " + category, name,
                                     entry.get("valueLine", line) + offset)
                        if category != "function":
                            symbols[path, module + "::" + name].append(symbol)
            elif kind in ("Import", "Extends"):
                target = posixpath.normpath(posixpath.join(posixpath.dirname(path),
                                                          tokens[1].strip('"').replace("\\", "/")))
                dependencies[path].append((target, "imports" if kind == "Import" else "extends", line))
                if kind == "Extends":
                    parents[path] = target
            else:
                name = tokens[1].strip('"')
                item = add(path, fid, kind, " ".join(tokens), line)
                entry["id"] = item
                if kind == "Requires":
                    contracts[path, name] = item

    for doc in docs:
        path = doc["path"]
        reachable, pending = set(), [path]
        while pending:
            current = pending.pop()
            if current in reachable:
                continue
            reachable.add(current)
            for target, relation, line in dependencies[current]:
                if current == path:
                    if target in files:
                        edge(files[path], files[target], relation, path, line)
                    else:
                        issues.append(f"{path}:{line} unresolved {relation} {target}")
                if target in files:
                    pending.append(target)
        for entry in doc["directives"]:
            if "id" not in entry:
                continue
            item, tokens, line = entry["id"], entry["tokens"], entry["line"]
            name = tokens[1].strip('"')
            if entry["kind"] in ("Implements", "Dispatch"):
                current, seen = path, set()
                while current in files and current not in seen:
                    seen.add(current)
                    if (current, name) in contracts:
                        edge(item, contracts[current, name], entry["kind"].lower(), path, line)
                        break
                    current = parents.get(current)
                else:
                    issues.append(f"{path}:{line} unresolved contract {name}")
            if entry["kind"] in ("Implements", "Requires"):
                typ = tokens[3].strip('"')
                matches = [s for p in reachable for s in symbols[p, typ]]
                if len(matches) == 1:
                    edge(item, matches[0], "references", path, line)
                else:
                    issues.append(f"{path}:{line} unresolved type {typ}")

    # Nested examples and workbenches have separate project roots.
    @lru_cache(None)
    def project(folder):
        if folder.parent == folder or any(folder.glob("*.csproj")):
            return folder
        return project(folder.parent)

    assets = defaultdict(set)
    for path, fid in files.items():
        if not path.endswith(".rune"):
            continue
        folder = project(Path(path).parent)
        relative = Path(path).relative_to(folder).as_posix()
        for alias in {relative, Path(path).name, relative.removeprefix("Assets/"),
                      relative.removeprefix("Assets/Shaders/")}:
            assets[folder, alias].add(fid)
            assets[folder, alias[:-5]].add(fid)
    for node in base:
        path = node.get("source_file") or ""
        if not path.endswith(".cs") or Path(node["label"]).name != Path(path).name or not Path(path).is_file():
            continue
        seen = set()
        for line, text in enumerate(Path(path).read_text(encoding="utf-8-sig").splitlines(), 1):
            for match in re.finditer(r'"([^"]+)"', text.split("//")[0]):
                if text[match.end():].lstrip().startswith("+") or text[:match.start()].rstrip().endswith("+"):
                    continue
                literal = match[1].replace("\\", "/")
                # Only the shader argument is a path. A pass or shader stage
                # can have the same name as an unrelated shader file.
                prefix = text[:match.start()]
                if not literal.endswith(".rune") and not re.search(
                        r"(?:\b(?:LoadShader|RuneShaderDefinition)\s*\(\s*|"
                        r"\bCreateEmbeddedMaterial\s*\([^,]*,[^,]*,\s*)$", prefix):
                    continue
                matches = assets.get((project(Path(path).parent), literal), set())
                if len(matches) != 1:
                    continue
                dst = next(iter(matches))
                if dst not in seen:
                    edge(node["id"], dst, "references", path, line, inferred=True)
                    seen.add(dst)
    return list(nodes.values()), edges, issues


def preserve_offline_html(output):
    """Reuse an inline library only if it matches the new export's integrity hash."""
    previous = OUT / "graph.html"
    if not previous.exists():
        return
    html = output.read_text(encoding="utf-8")
    tag = re.search(r'<script src="https://unpkg.com/vis-network[^"]+"\s+'
                    r'integrity="sha384-([^"]+)"[^>]*></script>', html)
    if not tag:
        return
    for script in re.findall(r"<script>\n(.*?)\n</script>", previous.read_text(encoding="utf-8"), re.S):
        if base64.b64encode(hashlib.sha384(script.encode()).digest()).decode() == tag[1]:
            output.write_text(html[:tag.start()] + "<script>\n" + script + "\n</script>" +
                              html[tag.end():], encoding="utf-8")
            return


def main():
    graph = json.loads((OUT / "graph.json").read_text(encoding="utf-8"))
    old = {n["id"] for n in graph["nodes"] if n.get("_origin") == "rune"}
    base = [n for n in graph["nodes"] if n["id"] not in old]
    links = [e for e in graph["links"] if e["source"] not in old and e["target"] not in old]
    docs = parse()
    nodes, edges, issues = extract(docs, base)
    ids = {n["id"] for n in base + nodes}
    if len(ids) != len(base) + len(nodes) or any(
            e["source"] not in ids or e["target"] not in ids for e in edges):
        raise ValueError("Duplicate IDs or missing Rune endpoints")

    # Preserve the original partition, adding one group per shader directory.
    labels = {n["community"]: n.get("community_name", str(n["community"]))
              for n in base if n.get("community") is not None}
    groups = {}
    for n in nodes:
        path = Path(n["source_file"])
        if path.parent not in groups:
            cid = max(labels, default=-1) + 1
            groups[path.parent] = cid
            labels[cid] = f"Rune {path.parts[0]} {path.parent.name}"
        cid = groups[path.parent]
        n.update(community=cid, community_name=labels[cid])
    graph.update(nodes=base + nodes, links=links + edges)
    counts = Counter(e["relation"] for e in edges)
    summary = (f"{len(docs)} Rune files, {len(nodes)} nodes, {len(edges)} edges, "
               f"{len(issues)} unresolved references")
    print(summary, counts)
    print(*issues[:5], sep="\n")
    report = (OUT / "GRAPH_REPORT.md").read_text(encoding="utf-8")
    report = report.split("<!-- end rune -->\n")[-1]
    report = report.replace(" Rune shader formats were outside detection.", "")
    report = (f"# Graphify with Rune\n\n{summary}.\n\n"
              f"Combined graph has {len(graph['nodes'])} nodes and {len(graph['links'])} edges. "
              "Rune groups follow shader directories. The original analysis below covers the base graph only. "
              "See [Rune diagnostics](rune.json) for unresolved dependencies and counts.\n\n"
              "<!-- end rune -->\n" + report)
    with TemporaryDirectory(dir=OUT) as tmp:
        stage = Path(tmp) / "graphify-out"
        stage.mkdir()
        for name, data in [("graph.json", graph), (".graphify_labels.json", labels),
                           ("rune.json", dict(files=[d["path"] for d in docs],
                                              relations=counts, unresolved=issues))]:
            (stage / name).write_text(json.dumps(data, ensure_ascii=False), encoding="utf-8")
        (stage / "GRAPH_REPORT.md").write_text(report, encoding="utf-8")
        subprocess.run([sys.executable, "-m", "graphify", "export", "html"],
                       cwd=tmp, check=True)
        if not (stage / "graph.html").is_file():
            raise ValueError("Graphify did not export HTML")
        preserve_offline_html(stage / "graph.html")
        for name in ("graph.json", "graph.html", "GRAPH_REPORT.md", ".graphify_labels.json", "rune.json"):
            # Inherit output-directory permissions rather than private temp ACLs.
            pending = OUT / (".rune-" + uuid4().hex)
            try:
                shutil.copyfile(stage / name, pending)
                pending.replace(OUT / name)
            finally:
                pending.unlink(missing_ok=True)


if __name__ == "__main__":
    main()

