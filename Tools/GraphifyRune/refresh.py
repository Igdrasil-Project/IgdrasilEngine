"""Local post-commit refresh for an existing engine graph and optional game links."""
import argparse
import json
import os
import re
import shutil
import subprocess
import sys
import time
from collections import Counter
from pathlib import Path
from tempfile import TemporaryDirectory

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / 'graphify-out'


def head():
    return subprocess.check_output(['git', 'rev-parse', 'HEAD'], text=True).strip()


def update(stage, revision):
    from graphify.analyze import god_nodes, suggest_questions, surprising_connections
    from graphify.build import build_merge
    from graphify.cluster import cluster, label_communities_by_hub, score_all
    from graphify.detect import detect_incremental, save_manifest
    from graphify.export import to_json
    from graphify.extract import extract
    from graphify.report import generate
    from graphify.watch import _read_build_excludes, _read_build_gitignore
    import graphify_rune

    scan = detect_incremental(ROOT, extra_excludes=_read_build_excludes(OUT),
                              gitignore=_read_build_gitignore(OUT))
    files = [Path(p) for p in scan['new_files'].get('code', [])]
    pending = [p for k in ('document', 'paper') for p in scan['new_files'].get(k, [])]
    print(f'{len(files)} code files changed, {len(scan["deleted_files"])} deleted, '
          f'{len(pending)} awaiting semantic extraction')
    old = json.loads((OUT/'graph.json').read_bytes())
    # The engine adapter adds a separate Rune partition after AST clustering.
    for field in ('nodes', 'links'):
        old[field] = [row for row in old[field] if row.get('_origin') != 'rune']
    # Graphify merges C# partial classes within one extraction batch only.
    # Include all partial declarations when a C# source changes or a previous
    # incremental run left duplicate halves. Graphify checks assembly identity.
    partial = Counter((meta.get('namespace'), meta.get('type_path'))
                      for n in old['nodes'] if (meta := n.get('metadata') or {}).get('is_partial'))
    if (any(str(p).endswith(('.cs', '.csproj')) for p in [*files, *scan['deleted_files']])
            or any(count > 1 for count in partial.values())):
        pattern = re.compile(rb'\bpartial\s+(?:class|struct|interface|record)\b')
        files = sorted(set(files).union(
            Path(p) for p in scan['files']['code']
            if p.endswith('.cs') and pattern.search(Path(p).read_bytes())))
    path = stage/'graph.json'
    path.write_text(json.dumps(old), encoding='utf8')
    data = extract(files, root=ROOT, cache_root=ROOT) if files else dict(nodes=[], edges=[])
    graph = build_merge([data], graph_path=str(path), prune_sources=scan['deleted_files'] or None,
                        root=str(ROOT), directed=old['directed'])
    if not graph:
        raise ValueError('Refusing to publish an empty graph')
    groups = cluster(graph)
    labels = label_communities_by_hub(graph, groups)
    prev = {n['id']: n.get('community_name') for n in old['nodes']}
    for cid, members in groups.items():
        top = Counter(prev[n] for n in members if prev.get(n)).most_common(1)
        if top and top[0][1] > .6 * len(members):
            labels[cid] = top[0][0]
    if not to_json(graph, groups, str(path), force=bool(scan['deleted_files'] or files),
                   built_at_commit=revision, community_labels=labels):
        raise ValueError('Graph export failed')
    report = generate(graph, groups, score_all(graph, groups), labels, god_nodes(graph),
                      surprising_connections(graph, groups), scan, dict(input=0, output=0),
                      str(ROOT), suggested_questions=suggest_questions(graph, groups, labels))
    report += f'\n\nAutomatic code update. Media excluded. {len(pending)} documents pending.\n'
    (stage/'GRAPH_REPORT.md').write_text(report, encoding='utf8')
    if (OUT/'graph.html').is_file():
        shutil.copyfile(OUT/'graph.html', stage/'graph.html')
    graphify_rune.OUT = stage
    graphify_rune.main([])
    final = json.loads(path.read_bytes())
    ids = {n['id'] for n in final['nodes']}
    if len(ids) != len(final['nodes']) or any(
            e['source'] not in ids or e['target'] not in ids for e in final['links']):
        raise ValueError('Invalid graph endpoints')
    if revision != head():
        print('Superseded by another commit')
        return False
    if pending:
        (OUT/'.needs_update').write_text('\n'.join(pending), encoding='utf8')
    for name in ('graph.html', 'GRAPH_REPORT.md', '.graphify_labels.json', 'rune.json', 'graph.json'):
        (stage/name).replace(OUT/name)
    save_manifest({'code': scan['files']['code']}, kind='both', root=ROOT,
                  scan_corpus={p for paths in scan['files'].values() for p in paths})
    print('Published', revision, len(ids), 'nodes', len(final['links']), 'edges')
    return True


def refresh_links(game, revision):
    from graphify.watch import _rebuild_lock

    target = game/'graphify-out'
    script = game/'Tools/GraphifyRune/engine_links.py'
    if not script.is_file() or not (target/'graph.json').is_file():
        print('Skipping links: missing sibling game index or adapter')
        return
    # The game takes the same lock while publishing its graph and links.
    with _rebuild_lock(target, blocking=True) as acquired:
        if not acquired:
            raise RuntimeError('Game graph locked')
        subprocess.run([sys.executable, '-B', script], cwd=game, check=True)
        index = json.loads((target/'engine-links.json').read_bytes())
        game_graph = json.loads((target/'graph.json').read_bytes())
        if index['engine'] != revision or index['game'] != game_graph.get('built_at_commit'):
            raise ValueError('Cross-project revision mismatch')
        print('Linked', index['engine'], 'to', index['game'])


def main():
    os.chdir(ROOT)
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--background', action='store_true')
    parser.add_argument('--game', action='store_true', help='Refresh sibling SpaceExplorationProject links')
    args = parser.parse_args()
    if args.background:
        command = [sys.executable, '-B', '-u', __file__]
        if args.game:
            command.append('--game')
        # Never pass a temporary Git index (e.g. commit --only) to the worker.
        env = os.environ.copy()
        for key in subprocess.check_output(['git', 'rev-parse', '--local-env-vars'], text=True).splitlines():
            env.pop(key, None)
        with (OUT/'post-commit.log').open('ab') as log:
            subprocess.Popen(command, stdin=subprocess.DEVNULL, stdout=log, stderr=log,
                             env=env, start_new_session=os.name != 'nt',
                             creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0))
        return
    from graphify.watch import _rebuild_lock
    with _rebuild_lock(OUT, blocking=True) as acquired:
        if not acquired:
            raise RuntimeError('Engine graph locked')
        revision = head()
        print(time.ctime(), 'Refreshing', revision)
        with TemporaryDirectory(dir=OUT) as tmp:
            stage = Path(tmp)/'graphify-out'
            stage.mkdir()
            published = update(stage, revision)
        if published and args.game:
            refresh_links(ROOT.parent/'SpaceExplorationProject', revision)
        print(time.ctime(), 'Finished', revision)


if __name__ == '__main__':
    main()
