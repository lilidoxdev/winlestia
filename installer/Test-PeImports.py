"""Vérifie que les DLL Visual C++ importées par le paquet y sont livrées (PC sans redistribuable)."""
import re
import struct
import sys
from pathlib import Path

RUNTIME = re.compile(r'^(msvcp|vcruntime|concrt|vccorlib|vcomp)\d+\w*\.dll$', re.IGNORECASE)


def imports(path):
    data = path.read_bytes()
    if data[:2] != b'MZ':
        return []
    pe = struct.unpack_from('<I', data, 0x3c)[0]
    if data[pe:pe + 4] != b'PE\0\0':
        return []
    count, optional_size = struct.unpack_from('<H', data, pe + 6)[0], struct.unpack_from('<H', data, pe + 20)[0]
    optional = pe + 24
    directory = optional + (112 if struct.unpack_from('<H', data, optional)[0] == 0x20b else 96)
    sections = [struct.unpack_from('<IIII', data, optional + optional_size + 40 * i + 8) for i in range(count)]

    def offset(rva):
        for size, virtual, raw_size, raw in sections:
            if virtual <= rva < virtual + max(size, raw_size):
                return raw + rva - virtual
        return None

    found = []
    table = struct.unpack_from('<I', data, directory + 8)[0]
    at = offset(table) if table else None
    while at is not None:
        name = struct.unpack_from('<I', data, at + 12)[0]
        if not name:
            break
        start = offset(name)
        found.append(data[start:data.index(b'\0', start)].decode('ascii', 'replace'))
        at += 20
    return found


def main(stage):
    # Dossiers que le chargeur voit : celui du module, de python.exe, de PySide6 et de shiboken6.
    venv = stage / 'Caelestia-Windows' / '.venv'
    packages = venv / 'Scripts' / 'Lib' / 'site-packages'
    shared = [venv / 'Scripts', packages / 'PySide6', packages / 'shiboken6']
    needed, missing = {}, []
    for path in stage.rglob('*'):
        if path.suffix.lower() not in ('.dll', '.pyd', '.exe'):
            continue
        for name in imports(path):
            if not RUNTIME.match(name):
                continue
            python = venv in path.parents
            # Sinon : dossier de l'exe qui charge (Glass-v5 pour les DLL natives sous runtimes\).
            places = [path.parent] + (shared if python else [stage / 'Glass-v5'])
            hit = next((d / name for d in places if (d / name).is_file()), None)
            if hit:
                needed.setdefault(name.lower(), str(hit.relative_to(stage)))
            else:
                missing.append(f'{path.relative_to(stage)} -> {name}')
    for name, where in sorted(needed.items()):
        print(f'{name}: {where}')
    if missing:
        print(f'MISSING Visual C++ runtime ({len(missing)}):', *missing[:20], sep='\n  ')
        return 1
    print('Visual C++ runtime: every import is shipped')
    return 0


if __name__ == '__main__':
    sys.exit(main(Path(sys.argv[1]).resolve()))
