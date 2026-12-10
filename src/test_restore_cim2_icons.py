"""Resource-only icon restoration; synthetic PE fixtures contain no game data."""
import importlib.util
from pathlib import Path
import struct
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]


def fixture(icon=b'old-icon', group=b'old-group', machine=0x14c):
    """Build a tiny PE with code, icon resources and an unrelated resource."""
    tree = {3: {1: {1033: icon}}, 14: {103: {1033: group}},
            16: {1: {1033: b'keep-version'}}}
    resources = bytearray()

    def allocate(size):
        offset = len(resources)
        resources.extend(bytes(size))
        return offset

    leaves = []

    def directory(node):
        offset = allocate(16 + 8 * len(node))
        struct.pack_into('<HH', resources, offset + 12, 0, len(node))
        for index, (key, value) in enumerate(sorted(node.items())):
            if isinstance(value, dict):
                child = directory(value) | 0x80000000
            else:
                child = allocate(16)
                leaves.append((child, value))
            struct.pack_into('<II', resources, offset + 16 + index * 8, key, child)
        return offset

    directory(tree)
    for offset, data in leaves:
        allocate((-len(resources)) % 4)
        content = allocate(len(data))
        resources[content:content + len(data)] = data
        struct.pack_into('<IIII', resources, offset, 0x2000 + content, len(data), 0, 0)
    assert len(resources) < 0x200
    data = bytearray(0x600)
    data[:2] = b'MZ'
    struct.pack_into('<I', data, 0x3c, 0x80)
    data[0x80:0x84] = b'PE\0\0'
    optional_size = 240 if machine == 0x8664 else 224
    struct.pack_into('<HHIIIHH', data, 0x84, machine, 2, 0, 0, 0, optional_size, 0x102)
    optional = 0x98
    struct.pack_into('<H', data, optional, 0x20b if machine == 0x8664 else 0x10b)
    struct.pack_into('<II', data, optional + 16, 0x1000, 0x1000)
    if machine == 0x8664:
        struct.pack_into('<Q', data, optional + 24, 0x140000000)
    else:
        struct.pack_into('<II', data, optional + 24, 0x2000, 0x400000)
    struct.pack_into('<II', data, optional + 32, 0x1000, 0x200)
    struct.pack_into('<II', data, optional + 56, 0x3000, 0x200)
    directories = optional + (112 if machine == 0x8664 else 96)
    struct.pack_into('<I', data, directories - 4, 16)
    struct.pack_into('<II', data, directories + 16, 0x2000, len(resources))
    sections = optional + optional_size
    struct.pack_into('<8sIIIIIIHHI', data, sections, b'.text', 0x200, 0x1000,
                     0x200, 0x200, 0, 0, 0, 0, 0x60000020)
    struct.pack_into('<8sIIIIIIHHI', data, sections + 40, b'.rsrc', 0x200, 0x2000,
                     0x200, 0x400, 0, 0, 0, 0, 0x40000040)
    data[0x200:0x400] = bytes(range(256)) * 2
    data[0x400:0x400 + len(resources)] = resources
    return bytes(data)


class RestoreIconsTest(unittest.TestCase):
    def setUp(self):
        path = ROOT / 'tools/restore_cim2_icons.py'
        self.assertTrue(path.exists(), 'icon restoration tool is missing')
        spec = importlib.util.spec_from_file_location('restore_cim2_icons', path)
        self.tool = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(self.tool)

    def test_restores_both_icon_types_and_preserves_every_other_byte(self):
        source = fixture(b'new-icon', b'new-group')
        target = fixture()
        result, record = self.tool.restore_icon_bytes(source, target)
        expected = fixture(b'new-icon', b'new-group')
        self.assertEqual(result, expected)
        self.assertEqual(target[0x200:0x400], result[0x200:0x400])
        self.assertTrue(record['only_icon_resource_bytes_changed'])
        self.assertEqual(len(record['resources']), 2)
        self.assertEqual(record['changed_resource_count'], 2)
        self.assertNotEqual(record['before_sha256'], record['after_sha256'])

    def test_rejects_resource_size_changes_without_mutation(self):
        target = fixture()
        with self.assertRaisesRegex(ValueError, 'size'):
            self.tool.restore_icon_bytes(fixture(b'too-long-icon'), target)
        self.assertEqual(target, fixture())

    def test_identical_icons_are_idempotent(self):
        target = fixture()
        result, record = self.tool.restore_icon_bytes(target, target)
        self.assertEqual(result, target)
        self.assertEqual(record['changed_resource_count'], 0)

    def test_refuses_output_outside_explicit_workspace(self):
        with self.assertRaisesRegex(ValueError, 'workspace'):
            self.tool.restore_file(ROOT / 'data/source.exe', ROOT.parent / 'outside.exe', ROOT)

    def test_file_restoration_preserves_source_and_writes_verified_target(self):
        temporary_root = ROOT / 'jobs/icon-tool-tests'
        temporary_root.mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(dir=temporary_root) as temporary:
            workspace = Path(temporary)
            source, target = workspace / 'source.exe', workspace / 'target.exe'
            original = fixture(b'new-icon', b'new-group')
            source.write_bytes(original)
            target.write_bytes(fixture())
            record = self.tool.restore_file(source, target, workspace)
            self.assertEqual(source.read_bytes(), original)
            self.assertEqual(target.read_bytes(), original)
            self.assertEqual(record['after_sha256'], self.tool.sha(original))
            self.assertEqual(sorted(p.name for p in workspace.iterdir()), ['source.exe', 'target.exe'])


if __name__ == '__main__':
    unittest.main()
