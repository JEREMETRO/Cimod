"""Trusted native DLL: reversible display patch, integrity, and component coexistence."""
from pathlib import Path
import sys
import os
import shutil
import subprocess

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'src'))
import clr
clr.AddReference(str(ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition
from Mono.Cecil.Cil import OpCodes
from System import Int32
from hidpi_patch import read_settings, apply, SPECS, _targets
from stage_transit_patch import fingerprint, method_shape, walk


def snapshot(module):
    # Prime Cecil's lazy value-type resolution before snapshotting.
    for t in walk(module.Types):
        for m in t.Methods:
            if m.HasBody:
                list(m.Body.Instructions); list(m.Body.Variables)
    return {str(m.FullName): (fingerprint(m), method_shape(m))
            for t in walk(module.Types) for m in t.Methods if m.HasBody
            and ((str(t.Name),str(m.Name)) in SPECS or str(t.Name).startswith('CIM2HiDpi')
                 or (str(t.Name),str(m.Name)) == ('UIDrawCall','Set'))}


def test_roundtrip():
    a = AssemblyDefinition.ReadAssembly(str(ROOT / 'data/test_Assembly-CSharp.dll'))
    try:
        before = snapshot(a.MainModule)
        refs = [str(r) for r in a.MainModule.AssemblyReferences]
        assert read_settings(a.MainModule) == {'enabled': False}
        apply(a.MainModule, {'enabled': True})
        assert read_settings(a.MainModule) == {'enabled': True}
        installed = snapshot(a.MainModule)
        apply(a.MainModule, {'enabled': True})
        assert snapshot(a.MainModule) == installed
        out = ROOT / 'jobs/test_workspace/hidpi/installed.dll'
        out.parent.mkdir(parents=True, exist_ok=True)
        a.Write(str(out))
        allow=out.parent/'native-allowlist.txt'
        allow.write_text('\n'.join(str(m.FullName) for m in _targets(a.MainModule).values()),encoding='utf-8')
    finally:
        a.Dispose()
    exe=out.parent/'native-integrity.exe'
    cecil=ROOT/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'
    shutil.copy2(cecil,out.parent/cecil.name)
    subprocess.run([str(Path(os.environ['WINDIR'])/'Microsoft.NET/Framework/v4.0.30319/csc.exe'),
                    '/nologo','/platform:x86','/out:'+str(exe),'/reference:'+str(cecil),
                    str(ROOT/'src/hidpi_integrity_harness.cs')],check=True)
    subprocess.run([str(exe),str(ROOT/'data/test_Assembly-CSharp.dll'),str(out),str(allow)],check=True)
    a = AssemblyDefinition.ReadAssembly(str(out))
    try:
        assert read_settings(a.MainModule) == {'enabled': True}
        apply(a.MainModule, {'enabled': False})
        assert snapshot(a.MainModule) == before
        assert [str(r) for r in a.MainModule.AssemblyReferences] == refs
        assert read_settings(a.MainModule) == {'enabled': False}
    finally:
        a.Dispose()


def test_corruption_refused():
    a = AssemblyDefinition.ReadAssembly(str(ROOT / 'data/test_Assembly-CSharp.dll'))
    try:
        apply(a.MainModule, {'enabled': True})
        helper = next(t for t in a.MainModule.Types if str(t.Name) == 'CIM2HiDpiV1')
        method = next(m for m in helper.Methods if str(m.Name) == 'LogicalSize')
        method.Body.Instructions[0].OpCode = OpCodes.Ldc_I4
        method.Body.Instructions[0].Operand = Int32(999)
        for operation in (lambda: read_settings(a.MainModule),
                          lambda: apply(a.MainModule, {'enabled': False})):
            try:
                operation()
            except RuntimeError:
                pass
            else:
                raise AssertionError('tampered helper accepted')
    finally:
        a.Dispose()


def test_coexistence():
    from ui_mesh_patch import install_ui_mesh_capacity,remove_ui_mesh_capacity
    for capacity_first in (True,False):
      for capacity_removed_first in (True,False):
        a = AssemblyDefinition.ReadAssembly(str(ROOT / 'data/test_Assembly-CSharp.dll'))
        try:
            native=snapshot(a.MainModule)
            if capacity_first:install_ui_mesh_capacity(a.MainModule)
            apply(a.MainModule, {'enabled': True})
            if not capacity_first:install_ui_mesh_capacity(a.MainModule)
            assert install_ui_mesh_capacity(a.MainModule, _inspect_only=True)
            assert read_settings(a.MainModule)=={'enabled':True}
            if capacity_removed_first:
                assert remove_ui_mesh_capacity(a.MainModule)
                assert read_settings(a.MainModule)=={'enabled':True}
                apply(a.MainModule, {'enabled':False})
            else:
                apply(a.MainModule, {'enabled':False})
                assert install_ui_mesh_capacity(a.MainModule,_inspect_only=True)
                assert remove_ui_mesh_capacity(a.MainModule)
            assert snapshot(a.MainModule)==native
        finally:
            a.Dispose()



def test_component_info():
    import hidpi_patch as hp
    a=AssemblyDefinition.ReadAssembly(str(ROOT/'data/test_Assembly-CSharp.dll'))
    try:
        assert hp.read_component_info(a.MainModule)=={'enabled':False,'requires_upgrade':False}
    finally:a.Dispose()


def test_shared_mesh_integrity():
    import hidpi_patch as hp
    from ui_mesh_patch import install_ui_mesh_capacity
    a=AssemblyDefinition.ReadAssembly(str(ROOT/'data/test_Assembly-CSharp.dll'))
    try:
        install_ui_mesh_capacity(a.MainModule);hp.apply(a.MainModule,{'enabled':True})
        setter=next(m for m in a.MainModule.GetType('UIDrawCall').Methods if str(m.Name)=='Set')
        call=next(i for i in setter.Body.Instructions if str(getattr(i.Operand,'Name',''))=='GeometryBoundsAlreadyUpdated')
        call.OpCode=OpCodes.Callvirt
        for read in (lambda:hp.read_component_info(a.MainModule),lambda:install_ui_mesh_capacity(a.MainModule,_inspect_only=True)):
            try:read()
            except RuntimeError:pass
            else:raise AssertionError('Invalid shared mesh bounds hook accepted')
        call.OpCode=OpCodes.Call
        repair=next(m for m in setter.DeclaringType.Methods if str(m.Name)=='CIM2_NormalizeUIBuffersV1')
        from Mono.Cecil.Cil import Instruction
        repair.Body.Instructions.Insert(0,Instruction.Create(OpCodes.Nop))
        try:hp.read_component_info(a.MainModule)
        except RuntimeError:pass
        else:raise AssertionError('Altered capacity repair hidden by HiDPI projection')
    finally:a.Dispose()



def legacy_specs(hp,first=False):
    result={}
    for key,directives in hp.SPECS.items():
        if key in hp.PANEL_SOURCE_METHODS or key in hp.DISPLAY_SOURCE_METHODS or key in hp.OPTIMIZATION_METHODS or key[0]=='SettingsDialog' or (first and key==('UIAtlas','get_texture')):continue
        kept=tuple(x for x in directives if not x.startswith('~') and x not in ('@FontRelativeSize','FontTextEffect','@FontPreparePanel','^WindowFlash','@EndSettingsWindow','^FocusCallbacks','@EndFontDrawLabel'))
        if kept:result[key]=kept
    return result


def test_first_preview_upgrade():
    import base64
    from unittest.mock import patch
    from System import Array, Byte
    from System.IO import MemoryStream
    import hidpi_patch as hp
    from hidpi_legacy_v1 import BLOB
    def old_template():
        stream=MemoryStream(Array[Byte](base64.b64decode(BLOB)))
        return AssemblyDefinition.ReadAssembly(stream),stream
    a=AssemblyDefinition.ReadAssembly(str(ROOT/'data/test_Assembly-CSharp.dll'))
    try:
        old_specs=legacy_specs(hp,first=True)
        with patch.object(hp,'SPECS',old_specs),patch.object(hp,'_template',old_template):
            hp._install(a.MainModule)
        assert hp.read_settings(a.MainModule)=={'enabled':True}
        assert hp.requires_upgrade(a.MainModule) is True
        hp.apply(a.MainModule,{'enabled':True})
        assert hp.read_settings(a.MainModule)=={'enabled':True}
        assert hp.requires_upgrade(a.MainModule) is False
        hp.apply(a.MainModule,{'enabled':False})
        assert hp.read_settings(a.MainModule)=={'enabled':False}
    finally:a.Dispose()

def test_previous_preview_upgrade():
    import base64
    from unittest.mock import patch
    from System import Array, Byte
    from System.IO import MemoryStream
    import hidpi_patch as hp
    from hidpi_legacy_v1 import PREVIOUS_BLOB
    def previous_template():
        stream=MemoryStream(Array[Byte](base64.b64decode(PREVIOUS_BLOB)))
        return AssemblyDefinition.ReadAssembly(stream),stream
    a=AssemblyDefinition.ReadAssembly(str(ROOT/'data/test_Assembly-CSharp.dll'))
    try:
        with patch.object(hp,'SPECS',legacy_specs(hp)),patch.object(hp,'_template',previous_template):hp._install(a.MainModule)
        assert hp.read_component_info(a.MainModule)=={'enabled':True,'requires_upgrade':True}
        hp.apply(a.MainModule,{'enabled':True})
        assert hp.read_component_info(a.MainModule)=={'enabled':True,'requires_upgrade':False}
        hp.apply(a.MainModule,{'enabled':False})
        assert hp.read_settings(a.MainModule)=={'enabled':False}
    finally:a.Dispose()


def test_light_preview_upgrade():
    import base64
    from unittest.mock import patch
    from System import Array, Byte
    from System.IO import MemoryStream
    import hidpi_patch as hp
    from hidpi_legacy_v1 import LIGHT_BLOB
    def light_template():
        stream=MemoryStream(Array[Byte](base64.b64decode(LIGHT_BLOB)))
        return AssemblyDefinition.ReadAssembly(stream),stream
    a=AssemblyDefinition.ReadAssembly(str(ROOT/'data/test_Assembly-CSharp.dll'))
    try:
        with patch.object(hp,'SPECS',legacy_specs(hp)),patch.object(hp,'_template',light_template):hp._install(a.MainModule)
        assert hp.read_component_info(a.MainModule)=={'enabled':True,'requires_upgrade':True}
        hp.apply(a.MainModule,{'enabled':True})
        assert hp.read_component_info(a.MainModule)=={'enabled':True,'requires_upgrade':False}
        hp.apply(a.MainModule,{'enabled':False})
        assert hp.read_settings(a.MainModule)=={'enabled':False}
    finally:a.Dispose()


def test_regular_preview_upgrade():
    import base64
    from unittest.mock import patch
    from System import Array, Byte
    from System.IO import MemoryStream
    import hidpi_patch as hp
    from hidpi_legacy_v1 import REGULAR_BLOB
    def regular_template():
        stream=MemoryStream(Array[Byte](base64.b64decode(REGULAR_BLOB)))
        return AssemblyDefinition.ReadAssembly(stream),stream
    a=AssemblyDefinition.ReadAssembly(str(ROOT/'data/test_Assembly-CSharp.dll'))
    try:
        with patch.object(hp,'SPECS',legacy_specs(hp)),patch.object(hp,'_template',regular_template):hp._install(a.MainModule)
        assert hp.read_component_info(a.MainModule)=={'enabled':True,'requires_upgrade':True}
        hp.apply(a.MainModule,{'enabled':True})
        assert hp.read_component_info(a.MainModule)=={'enabled':True,'requires_upgrade':False}
        hp.apply(a.MainModule,{'enabled':False})
        assert hp.read_settings(a.MainModule)=={'enabled':False}
    finally:a.Dispose()


def test_ink_preview_upgrade():
    import base64
    from unittest.mock import patch
    from System import Array, Byte
    from System.IO import MemoryStream
    import hidpi_patch as hp
    from hidpi_legacy_v1 import INK_BLOB
    def ink_template():
        stream=MemoryStream(Array[Byte](base64.b64decode(INK_BLOB)))
        return AssemblyDefinition.ReadAssembly(stream),stream
    a=AssemblyDefinition.ReadAssembly(str(ROOT/'data/test_Assembly-CSharp.dll'))
    try:
        with patch.object(hp,'SPECS',legacy_specs(hp)),patch.object(hp,'_template',ink_template):hp._install(a.MainModule)
        assert hp.read_component_info(a.MainModule)=={'enabled':True,'requires_upgrade':True}
        hp.apply(a.MainModule,{'enabled':True})
        assert hp.read_component_info(a.MainModule)=={'enabled':True,'requires_upgrade':False}
        hp.apply(a.MainModule,{'enabled':False})
        assert hp.read_settings(a.MainModule)=={'enabled':False}
    finally:a.Dispose()




def test_spacing_preview_upgrade():
    import base64
    from unittest.mock import patch
    from System import Array, Byte
    from System.IO import MemoryStream
    import hidpi_patch as hp
    from hidpi_legacy_v1 import SPACING_BLOB
    def ink_template():
        stream=MemoryStream(Array[Byte](base64.b64decode(SPACING_BLOB)))
        return AssemblyDefinition.ReadAssembly(stream),stream
    a=AssemblyDefinition.ReadAssembly(str(ROOT/'data/test_Assembly-CSharp.dll'))
    try:
        with patch.object(hp,'SPECS',{k:tuple(v for v in vs if v not in ('@FontRelativeSize','FontTextEffect','@FontPreparePanel','^WindowFlash','@EndSettingsWindow','^FocusCallbacks','@EndFontDrawLabel')) for k,vs in hp.SPECS.items() if k[0]!='SettingsDialog' and k not in hp.PANEL_SOURCE_METHODS and k not in hp.DISPLAY_SOURCE_METHODS and k not in hp.OPTIMIZATION_METHODS}),patch.object(hp,'_template',ink_template):hp._install(a.MainModule)
        assert hp.read_component_info(a.MainModule)=={'enabled':True,'requires_upgrade':True}
        hp.apply(a.MainModule,{'enabled':True})
        assert hp.read_component_info(a.MainModule)=={'enabled':True,'requires_upgrade':False}
        hp.apply(a.MainModule,{'enabled':False})
        assert hp.read_settings(a.MainModule)=={'enabled':False}
    finally:a.Dispose()




def test_label_layout_callsites():
    import hidpi_patch as hp
    a=AssemblyDefinition.ReadAssembly(str(ROOT/'data/test_Assembly-CSharp.dll'))
    try:
        hp._install(a.MainModule)
        expected={('UILabel','get_processedText','FontWrapLabel'):3,('UILabel','get_relativeSize','FontMeasureLabel'):1,
          ('UILabel','OnFill','FontLabelPrint'):3,('UIInput','UpdateLabel','FontWrapLabel'):1,('UITextList','Add','FontWrapLabel'):1}
        for (owner,name,bridge),count in expected.items():
            calls=[i for t in a.MainModule.Types if str(t.Name)==owner for m in t.Methods if str(m.Name)==name and m.HasBody
                   for i in m.Body.Instructions if str(getattr(getattr(i.Operand,'DeclaringType',None),'Name',''))=='CIM2HiDpiV1' and str(getattr(i.Operand,'Name',''))==bridge]
            assert len(calls)==count,(owner,name,bridge,len(calls),count)
    finally:a.Dispose()


def test_original_relative_box_covers_the_empty_natural_wrap_branch():
    import hidpi_patch as hp
    a=AssemblyDefinition.ReadAssembly(str(ROOT/'data/test_Assembly-CSharp.dll'))
    try:
        hp._install(a.MainModule)
        method=next(m for t in a.MainModule.Types if str(t.Name)=='UILabel' for m in t.Methods if str(m.Name)=='get_relativeSize')
        instructions=list(method.Body.Instructions)
        assert str(instructions[0].Operand)=='CIM2_HIDPI_BRIDGE_BEGIN:FontRelativeSize', 'relative-size empty branch still bypasses the original box oracle'
        call=next(i for i in instructions if str(getattr(i.Operand,'Name',''))=='FontRelativeSize')
        assert call.Next.OpCode==OpCodes.Brfalse
        assert str(call.Next.Next.Next.OpCode)=='ret'
    finally:a.Dispose()


def test_pacing_preview_natural_font_upgrade(legacy_module='hidpi_legacy_pacing_preview_v1'):
    import base64, zlib
    from unittest.mock import patch
    from System import Array, Byte
    from System.IO import MemoryStream
    import hidpi_patch as hp
    import importlib
    legacy=importlib.import_module(legacy_module)
    COMPRESSED_BLOB,old_specs=legacy.COMPRESSED_BLOB,legacy.SPECS
    def old_template():
        stream=MemoryStream(Array[Byte](zlib.decompress(base64.b64decode(COMPRESSED_BLOB))))
        return AssemblyDefinition.ReadAssembly(stream),stream
    for upgrade in (False,True):
        a=AssemblyDefinition.ReadAssembly(str(ROOT/'data/test_Assembly-CSharp.dll'))
        try:
            before=snapshot(a.MainModule)
            with patch.object(hp,'SPECS',old_specs),patch.object(hp,'_template',old_template):hp._install(a.MainModule)
            assert hp.read_component_info(a.MainModule)=={'enabled':True,'requires_upgrade':True}
            if upgrade:
                hp.apply(a.MainModule,{'enabled':True})
                assert hp.read_component_info(a.MainModule)=={'enabled':True,'requires_upgrade':False}
            hp.apply(a.MainModule,{'enabled':False})
            assert hp.read_settings(a.MainModule)=={'enabled':False}
            assert snapshot(a.MainModule)==before
        finally:a.Dispose()


if __name__ == '__main__':
    test_pacing_preview_natural_font_upgrade()
    test_pacing_preview_natural_font_upgrade('hidpi_legacy_natural_preview_v1')
    test_pacing_preview_natural_font_upgrade('hidpi_legacy_natural_bounds_v1')
    test_original_relative_box_covers_the_empty_natural_wrap_branch(); test_label_layout_callsites(); test_roundtrip(); test_corruption_refused(); test_coexistence(); test_first_preview_upgrade(); test_previous_preview_upgrade(); test_light_preview_upgrade(); test_regular_preview_upgrade(); test_ink_preview_upgrade(); test_spacing_preview_upgrade(); test_component_info()
    print('hidpi patch roundtrip, integrity and UI mesh coexistence passed')
    test_shared_mesh_integrity()
