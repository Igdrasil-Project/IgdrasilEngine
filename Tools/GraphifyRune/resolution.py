import hashlib
import json
import re
from uuid import uuid4
import subprocess
import xml.etree.ElementTree as ET
from pathlib import Path


CACHE = Path('graphify-out/cache/slangd')


def compiler_inputs():
    # .NET embeds HEAD in the assembly version. Hash the Slang bridge and
    # linked language-server sources instead of invalidating on every commit.
    folder = Path(__file__).resolve().parent
    project = folder / 'GraphifyRune.csproj'
    sources = [project, *sorted(folder.glob('*.cs'))]
    for item in ET.parse(project).iter('Compile'):
        sources.extend(folder / name.strip() for name in item.get('Include', '').split(';')
                       if name.strip())
    digest = hashlib.sha256()
    for path in sources:
        digest.update(hashlib.sha256(path.read_bytes()).digest())
    return digest.hexdigest()


def lookups(tasks, executable):
    """Cache only compiler coordinates. Rebind them to current node IDs on every run."""
    dll = Path(__file__).parent / 'bin/Debug/net8.0/GraphifyRune.dll'
    folder = CACHE
    folder.mkdir(parents=True, exist_ok=True)
    version = (str(executable), Path(executable).stat().st_mtime_ns, compiler_inputs())
    results, missing = {}, {}
    for i, (_, request, *_) in enumerate(tasks):
        digest = hashlib.sha256(json.dumps([version, request]).encode()).hexdigest()
        path = folder / (digest + '.json')
        if path.exists():
            try:
                rows = json.loads(path.read_bytes())
                if isinstance(rows, list) and len(rows) == len(tasks[i][3]):
                    results[i] = rows
                    continue
            except (ValueError, OSError):
                pass
        missing[i] = path
    print(f'Slang cache: {len(results)} hits, {len(missing)} misses')
    if missing:
        payload = ''.join(json.dumps(tasks[i][1]) + '\n' for i in missing)
        replies = subprocess.check_output(['dotnet', dll, '--slang', executable],
                                          input=payload.encode(), timeout=600).splitlines()
        for (i, path), raw in zip(missing.items(), replies, strict=True):
            results[i] = json.loads(raw)
            if len(results[i]) != len(tasks[i][3]):
                raise ValueError('Incomplete slangd reply')
            tmp = path.with_suffix('.'+uuid4().hex+'.tmp')
            tmp.write_bytes(raw)
            tmp.replace(path)
    return [results[i] for i in range(len(tasks))]


def read_profiles(paths):
    """Match RuneShaderDefines.Read, including case-sensitive macro and pass names."""
    def validate(raw):
        cfg = {key.lower(): val for key, val in raw.items()}
        if set(cfg) - {'all', 'compute', 'vertex', 'fragment', 'passes'}:
            raise ValueError('Unknown Rune define group')
        for key, group in cfg.items():
            for macros in (group.values() if key == 'passes' else [group]):
                for name, value in macros.items():
                    if not re.fullmatch('[a-zA-Z_][a-zA-Z_0-9]*', name) or type(value) is not int or not -2**31 <= value < 2**31:
                        raise ValueError(f'Invalid integer define: {name}')
        return cfg

    def read(path):
        return json.loads(path.read_text(encoding='utf-8-sig'))

    profiles = []
    for path in map(Path, paths):
        obj = read(path)
        if 'shaderDefines' in obj:
            profile = {name: validate(read(path.parent / value) if isinstance(value, str) else value)
                       for name, value in obj['shaderDefines'].items()}
        else:
            profile = {None: validate(obj)}
        label = path.name if not any(name == path.name for name, _ in profiles) else str(path)
        profiles.append((label, profile))
    return profiles or [('default', {})]
