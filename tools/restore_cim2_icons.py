"""Copy matching PE icon resource bytes without rebuilding the executable.

This deliberately rejects a different resource layout or size. Unity 4's x86
game and x64 standalone template use matching icon slots, so their icon bytes
can be replaced while preserving every other byte, including PE headers/code.
Uses the project's pinned pefile dependency; does not execute either input.
"""
from pathlib import Path
import argparse
import hashlib
import json
import os
import tempfile

import pefile

ROOT = Path(__file__).resolve().parents[1]
ICON_TYPES = frozenset((3, 14))  # RT_ICON and RT_GROUP_ICON


def sha(data):
    return hashlib.sha256(data).hexdigest()


def resource_spans(data):
    """Return resource identities and exact file spans, never loading PE code."""
    pe = pefile.PE(data=data, fast_load=True)
    try:
        pe.parse_data_directories(directories=[pefile.DIRECTORY_ENTRY['IMAGE_DIRECTORY_ENTRY_RESOURCE']])
        root = getattr(pe, 'DIRECTORY_ENTRY_RESOURCE', None)
        if root is None:
            raise ValueError('PE has no resource directory')
        result = {}

        def walk(entries, path=()):
            for entry in entries:
                key = str(entry.name) if entry.name is not None else entry.id
                identity = path + (key,)
                if hasattr(entry, 'directory'):
                    walk(entry.directory.entries, identity)
                    continue
                if len(identity) != 3 or identity in result:
                    raise ValueError('Invalid resource identity')
                rva, size = entry.data.struct.OffsetToData, entry.data.struct.Size
                section = pe.get_section_by_rva(rva)
                if section is None or section.Characteristics & 0x20000000:
                    raise ValueError('Resource does not belong to a non-executable section')
                offset = pe.get_offset_from_rva(rva)
                if (offset < pe.OPTIONAL_HEADER.SizeOfHeaders or
                        offset + size > len(data) or
                        offset + size > section.PointerToRawData + section.SizeOfRawData):
                    raise ValueError('Resource span is outside its raw section')
                result[identity] = (offset, size)

        walk(root.entries)
        return result
    finally:
        pe.close()


def restore_icon_bytes(source, target):
    """Return patched bytes and proof that only existing icon spans changed."""
    source_spans, target_spans = resource_spans(source), resource_spans(target)
    source_icons = {key for key in source_spans if key[0] in ICON_TYPES}
    target_icons = {key for key in target_spans if key[0] in ICON_TYPES}
    if not source_icons or {key[0] for key in source_icons} != ICON_TYPES:
        raise ValueError('Source must contain both icon resource types')
    if source_icons != target_icons:
        raise ValueError('Source and target icon resource identities differ')
    patched = bytearray(target)
    allowed = bytearray(len(target))
    rows = []
    for key in sorted(source_icons, key=repr):
        source_offset, size = source_spans[key]
        offset, target_size = target_spans[key]
        if size != target_size:
            raise ValueError('Icon resource size mismatch: ' + repr(key))
        for other_key, (other_offset, other_size) in target_spans.items():
            if other_key != key and offset < other_offset + other_size and other_offset < offset + size:
                raise ValueError('Overlapping resource spans')
        before = target[offset:offset + size]
        after = source[source_offset:source_offset + size]
        patched[offset:offset + size] = after
        allowed[offset:offset + size] = b'\x01' * size
        rows.append(dict(key=list(key),offset=offset,size=size,before_sha256=sha(before),
                         after_sha256=sha(after),changed=before != after))
    result = bytes(patched)
    if len(result) != len(target) or any(a != b and not allowed[i] for i, (a, b) in enumerate(zip(target, result))):
        raise AssertionError('Unexpected change outside icon resource bytes')
    if resource_spans(result) != target_spans:
        raise AssertionError('PE resource directory changed')
    record = dict(source_sha256=sha(source),before_sha256=sha(target),after_sha256=sha(result),
                  size=len(result),changed_resource_count=sum(row['changed'] for row in rows),
                  resources=rows,only_icon_resource_bytes_changed=True,
                  pe_headers_code_and_other_resources_unchanged=True)
    return result, record


def restore_file(source, target, workspace=ROOT):
    """Atomically update one explicitly workspace-contained target."""
    workspace = Path(workspace).resolve()
    target = Path(target).resolve()
    source = Path(source).resolve()
    if not target.is_relative_to(workspace):
        raise ValueError('Target must remain inside the explicit workspace')
    if source == target:
        raise ValueError('Source and target must differ')
    source_bytes, before = source.read_bytes(), target.read_bytes()
    after, record = restore_icon_bytes(source_bytes, before)
    record.update(source=str(source), target=str(target))
    if after == before:
        return record
    temporary = None
    try:
        with tempfile.NamedTemporaryFile(dir=target.parent, prefix='cim2-icon-', suffix='.tmp', delete=False) as staged:
            temporary = Path(staged.name)
            staged.write(after)
        if temporary.read_bytes() != after or target.read_bytes() != before:
            raise RuntimeError('Staged verification failed or target changed during restoration')
        os.replace(temporary, target)
        if target.read_bytes() != after:
            raise RuntimeError('Target verification failed after replacement')
    finally:
        if temporary is not None:
            temporary.unlink(missing_ok=True)
    return record


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--source', type=Path, required=True)
    parser.add_argument('--target', type=Path, required=True)
    parser.add_argument('--report', type=Path, required=True)
    args = parser.parse_args()
    report = args.report.resolve()
    if not report.is_relative_to(ROOT):
        raise ValueError('Report must remain inside this workspace')
    report.parent.mkdir(parents=True, exist_ok=True)
    target = args.target.resolve()
    if not target.is_relative_to(ROOT):
        raise ValueError('Target must remain inside this workspace')
    backup = report.with_suffix('.before.exe')
    before = target.read_bytes()
    if backup.exists() and backup.read_bytes() != before:
        raise ValueError('Refusing to replace a different existing backup')
    if not backup.exists():
        backup.write_bytes(before)
    record = restore_file(args.source, target)
    record['backup'] = str(backup)
    report.write_text(json.dumps(record, ensure_ascii=False, indent=2) + '\n', encoding='utf8')
    print(json.dumps(record, ensure_ascii=False, indent=2))


if __name__ == '__main__':
    main()
