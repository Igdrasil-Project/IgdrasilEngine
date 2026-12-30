"""Resolve authored Rune references using the Rune language server's slangd client."""
from resolution import lookups
import re
from collections import defaultdict

# Keep offsets intact, including newlines, when skipping comments and literals.
TRIVIA = re.compile(r'//[^\n]*|/\*.*?\*/|"(?:\\.|[^"\\])*"', re.S)
TYPE = re.compile(r'\b(struct|interface|enum)\s+(\w+)\s*([^;{}]*)\{')
FUNC = re.compile(
    r'(?m)^[ \t]*(?:(?:static|inline|public|private|export|precise|virtual)\s+)*'
    r'((?!return\b|else\b|if\b|while\b|for\b)[\w:<>]+)\s+(\w+)\s*(?:<[^;(){}]+>\s*)?'
    r'\(((?:[^;{}()]|\([^;{}()]*\))*)\)\s*(?::\s*\w+\s*)?([;{])')
CALL = re.compile(r'\b(\w+)\s*(?:<[\w:\s,]+>\s*)?\(')


def position(text, index):
    start = text.rfind('\n', 0, index) + 1
    return (text.count('\n', 0, index), len(text[start:index].encode('utf-16-le')) // 2)


class Body:
    def __init__(self, path, text, line, namespace, parent, add):
        self.path, self.text, self.line, self.namespace = path, text, line, namespace
        self.targets = {}
        self.stage = self.pass_name = None
        self.queries = []
        self.methods = defaultdict(list)
        self.types = {}
        clean = TRIVIA.sub(lambda m: re.sub(r'[^\n]', ' ', m[0]), text)
        stack, ends = [], {}
        for m in re.finditer('[{}]', clean):
            if m[0] == '{':
                stack.append(m.start())
            elif stack:
                ends[stack.pop()] = m.start()

        def declare(match, category, owner):
            loc = position(text, match.start(2))
            symbol = add(path, owner, 'Slang ' + category, match[2], line + loc[0])
            self.targets[loc] = (symbol, match[2], category)
            return symbol

        scopes = []
        for m in TYPE.finditer(clean):
            ident = declare(m, m[1], parent)
            self.types[namespace.replace('/', '::') + '::' + m[2]] = ident
            scopes.append((m.end(), ends.get(m.end()-1, m.end()), ident, m[1]))
            if m[1] == 'struct' and m[3].lstrip().startswith(':'):
                for base in re.finditer(r'\b(\w+)\s*(?=,|$)', m[3]):
                    self.queries.append((ident, 'implements', base[1], m.start(3)+base.start(1)))
        for m in FUNC.finditer(clean):
            scope = next((s for s in reversed(scopes) if s[0] <= m.start() < s[1]), None)
            prototype = m[4] == ';'
            if prototype and (scope is None or scope[3] != 'interface'):
                continue
            owner = scope[2] if scope else parent
            ident = declare(m, 'requirement' if prototype else 'function', owner)
            if scope:
                # Name and parameter count alone are insufficient for overloads.
                args = [re.sub(r'\s+\w+$', '', a.strip()) for a in m[3].split(',') if a.strip()]
                signature = tuple(t.split('::')[-1] for t in [m[1], *args])
                self.methods[owner].append((m[2], signature, ident, line + position(text, m.start(2))[0]))
            if not prototype:
                for call in CALL.finditer(clean, m.end(), ends.get(m.end()-1, m.end())):
                    self.queries.append((ident, 'calls', call[1], call.start(1)))


def project(bodies, focus):
    """Project imported modules into namespaces and retain exact declaration coordinates."""
    parts, targets, names = [], {}, set()
    method_names = {m[0] for body in bodies for group in body.methods.values() for m in group}
    line = 0
    for body in bodies:
        ns = body.namespace.split('/') if body.namespace else []
        prefix = ''.join('namespace ' + n + ' { ' for n in ns) + '\n'
        parts.append(prefix + body.text + '\n' + '}' * len(ns) + '\n')
        line += 1
        if body is focus:
            origin = line
        for (row, col), target in body.targets.items():
            targets[row + line, col] = target
            names.add(target[1])
        line += body.text.count('\n') + 2
    positions, sites = [], []
    for src, relation, name, offset in focus.queries:
        if relation == 'calls' and name not in names and not focus.text[:offset].endswith('RuneContracts::'):
            continue  # Skip built-ins and names with no indexed declaration.
        # A texture's .Load() cannot bind to a free function named Load.
        if relation == 'calls' and name not in method_names and focus.text[:offset].rstrip().endswith('.'):
            continue
        row, col = position(focus.text, offset)
        positions.append(dict(line=row+origin, character=col+int(len(name)>1)))
        sites.append((src, relation, name, focus.line + row))
    return dict(text=''.join(parts), positions=positions), targets, sites


def tasks_for(bodies, dependencies, profiles):
    """Analyze modules with each importing pass's defines, not unrelated stages."""
    used = set()
    seen = set()

    def imports_for(body):
        group, visited = [], set()

        def visit(path):
            if path in visited:
                return
            visited.add(path)
            for dep, stage, pass_name in dependencies.get(path, []):
                if not stage or (stage.lower() == body.stage and pass_name == body.pass_name):
                    visit(dep)
            group.extend(b for b in bodies.get(path, []) if b.namespace and b is not body)

        visit(body.path)
        return group

    def task(body, flags, context):
        key = body, tuple(sorted(flags.items())), context
        if key in seen or not body.queries:
            return
        seen.add(key)
        group = imports_for(body)
        request, targets, sites = project([*group, body], body)
        if not sites:
            return
        if flags:
            prefix = ''.join(f'#define {k} {v}\n' for k, v in key[1])
            request['text'] = prefix + request['text']
            for pos in request['positions']:
                pos['line'] += len(flags)
            targets = {(row + len(flags), col): target for (row, col), target in targets.items()}
        variant = context + (':' + ','.join(f'{k}={v}' for k, v in key[1]) if flags else '')
        yield body, request, targets, sites, variant

    for group in bodies.values():
        for body in group:
            if body.namespace:
                continue
            for label, profile in profiles:
                cfg = profile.get(body.shader, profile.get(None, {}))
                flags = {**cfg.get('all', {}), **cfg.get(body.stage, {}),
                         **cfg.get('passes', {}).get(body.pass_name, {})}
                for module in imports_for(body):
                    used.add(module)
                    yield from task(module, flags, label)
                yield from task(body, flags, label)
    for group in bodies.values():
        for body in group:
            if body.namespace and body not in used:
                for label, profile in profiles:
                    yield from task(body, profile.get(None, {}).get('all', {}), label)


def resolve(bodies, dependencies, executable, edge, profiles):
    methods = {k: v for group in bodies.values() for body in group for k, v in body.methods.items()}
    tasks = list(tasks_for(bodies, dependencies, profiles))
    replies = lookups(tasks, executable)
    misses = set()
    for (body, _, targets, sites, variant), raw in zip(tasks, replies, strict=True):
        for (src, rel, name, line), loc in zip(sites, raw, strict=True):
            target = targets.get((loc['line'], loc['character'])) if loc else None
            expected = ('interface',) if rel == 'implements' else ('function', 'requirement', 'struct')
            if not target or target[1] != name or target[2] not in expected:
                misses.add(f'{body.path}:{line} unresolved {rel} {name} [{variant}]')
                continue
            dst = target[0]
            if target[2] == 'struct':
                rel = 'constructs'
            edge(src, dst, rel, body.path, line, evidence='slangd', variant=variant)
            if rel == 'implements':
                for method, signature, requirement, _ in methods.get(dst, []):
                    matches = [(ident, row) for key, args, ident, row in methods.get(src, [])
                               if key == method and args == signature]
                    if len(matches) == 1:
                        ident, row = matches[0]
                        edge(ident, requirement, 'implements', body.path, row, inferred=True,
                             evidence='interface signature', variant=variant)
                    else:
                        misses.add(f'{body.path}:{line} unmatched {name}.{method}')
    return sorted(misses)
