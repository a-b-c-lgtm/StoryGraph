#!/usr/bin/env python3
"""Inspect StoryGraph revision indexes from an export or a runtime dump."""
import argparse
import json
import re
import sys
from pathlib import Path

MAGIC = 'STORYGRAPH-REVISIONS'
ESCAPES = {'\\': '\\', 't': '\t', 'r': '\r', 'n': '\n'}


def unescape(path):
    decoded = []
    cursor = 0
    while cursor < len(path):
        char = path[cursor]
        cursor += 1
        if char == '\\':
            if cursor == len(path) or path[cursor] not in ESCAPES:
                raise ValueError('invalid path escape')
            char = ESCAPES[path[cursor]]
            cursor += 1
        elif char in '\t\r\0':
            raise ValueError('unescaped control character in path')
        decoded.append(char)
    return ''.join(decoded)


def read_index(text):
    lines = text.split('\n')
    header, _, version = lines.pop(0).partition('\t')
    if header != MAGIC or not version:
        raise ValueError('invalid index header')
    if version not in ('1', '2'):
        raise ValueError(f'unsupported format version {version!r}')
    if lines and lines[-1] == '':
        lines.pop()
    entries = []
    seen = set()
    for number, line in enumerate(lines, start=2):
        revision, _, escaped = line.partition('\t')
        try:
            if not re.fullmatch('[0-9a-fA-F]{64}', revision):
                raise ValueError('invalid revision hash')
            certificate = None
            if version == '2':
                marker, separator, escaped = escaped.partition('\t')
                if not separator or not re.fullmatch(r'-|[0-9a-fA-F]|[0-9a-fA-F]{64}', marker):
                    raise ValueError('invalid structural validation certificate')
                certificate = None if marker == '-' else marker
            path = unescape(escaped)
            if not path.startswith('res://') or len(path) == len('res://'):
                raise ValueError('invalid resource path')
            if path in seen:
                raise ValueError('duplicate resource path')
        except ValueError as error:
            raise ValueError(f'line {number}: {error}') from error
        seen.add(path)
        entry = {'path': path, 'revision': revision}
        if version == '2':
            entry['structural_validation'] = certificate
        entries.append(entry)
    return {'format_version': int(version), 'entries': entries}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('index', help='Index file, directory of extracted indexes, or - for standard input')
    parser.add_argument('--json', action='store_true', help='Write a JSON array for automated analysis')
    args = parser.parse_args()
    path = Path(args.index)
    if args.index == '-':
        files = [None]
    else:
        files = sorted(path.rglob('*.idx')) if path.is_dir() else [path]
    if not files:
        parser.exit(1, f'{path}: no .idx files found\n')
    rows = []
    for file in files:
        source = str(file) if file is not None else 'stdin'
        try:
            data = file.read_bytes() if file is not None else sys.stdin.buffer.read()
            rows.append({'source': source, **read_index(data.decode('utf-8'))})
        except (OSError, ValueError) as error:
            parser.exit(1, f'{source}: {error}\n')
    if args.json:
        print(json.dumps(rows, indent=2, ensure_ascii=False))
    else:
        for row in rows:
            print(f"{row['source']}  (index format {row['format_version']})")
            for entry in row['entries']:
                certificate = entry.get('structural_validation')
                suffix = f'  structural validation={certificate}' if certificate is not None else ''
                print(f"{entry['revision']}  {entry['path']!r}{suffix}")


if __name__ == '__main__':
    main()
