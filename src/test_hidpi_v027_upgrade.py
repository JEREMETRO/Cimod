"""Upgrade the exact released 0.2.7 helper; reject altered old helpers."""
import base64
import zlib
from unittest.mock import patch
from test_hidpi_patch import ROOT, snapshot
from Mono.Cecil import AssemblyDefinition
from Mono.Cecil.Cil import OpCodes
from System import Array, Byte, Int32
from System.IO import MemoryStream
import hidpi_patch as hp
from hidpi_legacy_v027 import COMPRESSED_BLOB
from hidpi_legacy_v028_quick import COMPRESSED_BLOB as QUICK_BLOB
from hidpi_legacy_v029 import COMPRESSED_BLOB as RELEASE029_BLOB


def released_template():
    stream = MemoryStream(Array[Byte](zlib.decompress(base64.b64decode(COMPRESSED_BLOB))))
    return AssemblyDefinition.ReadAssembly(stream), stream


def check(upgrade, corrupt=False, quick=False, release029=False):
    assembly = AssemblyDefinition.ReadAssembly(str(ROOT / 'data/test_Assembly-CSharp.dll'))
    try:
        native = snapshot(assembly.MainModule)
        old_specs={k:v for k,v in hp.SPECS.items() if k not in hp.OPTIMIZATION_METHODS}
        with patch(__name__+'.COMPRESSED_BLOB', RELEASE029_BLOB if release029 else QUICK_BLOB if quick else COMPRESSED_BLOB), patch.object(hp, '_template', released_template), patch.object(hp,'SPECS',old_specs):
            hp._install(assembly.MainModule)
        assert hp.read_component_info(assembly.MainModule) == {'enabled': True, 'requires_upgrade': True}
        if corrupt:
            helper = next(t for t in assembly.MainModule.Types if str(t.Name) == hp.HELPER)
            method = next(m for m in helper.Methods if str(m.Name) == 'LogicalSize')
            method.Body.Instructions[0].OpCode = OpCodes.Ldc_I4
            method.Body.Instructions[0].Operand = Int32(999)
            try:
                hp.apply(assembly.MainModule, {'enabled': True})
            except RuntimeError:
                return
            raise AssertionError('Altered released helper accepted')
        if upgrade:
            hp.apply(assembly.MainModule, {'enabled': True})
            assert hp.read_component_info(assembly.MainModule) == {'enabled': True, 'requires_upgrade': False}
        hp.apply(assembly.MainModule, {'enabled': False})
        assert snapshot(assembly.MainModule) == native
    finally:
        assembly.Dispose()


if __name__ == '__main__':
    check(True)
    check(False)
    check(False, True)
    check(True, quick=True)
    check(False, quick=True)
    check(False, True, quick=True)
    check(True, release029=True)
    check(False, release029=True)
    check(False, True, release029=True)
    print('PASS released 0.2.7, 0.2.8 quick and 0.2.9 upgrade, direct removal, native restoration and altered-helper rejection')
