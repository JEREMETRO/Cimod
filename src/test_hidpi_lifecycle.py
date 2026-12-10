"""Native panel geometry must see the selected provider on its first fill."""
from pathlib import Path
import clr

ROOT=Path(__file__).resolve().parents[1]
clr.AddReference(str(ROOT/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition
from hidpi_patch import apply

assembly=AssemblyDefinition.ReadAssembly(str(ROOT/'data/test_Assembly-CSharp.dll'))
try:
    apply(assembly.MainModule,{'enabled':True})
    panel=next(t for t in assembly.MainModule.Types if str(t.Name)=='UIPanel')
    late=next(m for m in panel.Methods if str(m.Name)=='LateUpdate')
    calls=[str(i.Operand) for i in late.Body.Instructions]
    def index(name):
        matches=[i for i,text in enumerate(calls) if name in text]
        assert len(matches)==1, ('Missing or duplicate lifecycle hook',name,matches)
        return matches[0]
    assert index('CIM2HiDpiV1::FontPreparePanel') < index('UIPanel::UpdateTransformMatrix'), 'Prepare the font provider before the first panel geometry pass'
    assert index('UIPanel::UpdateWidgets') < index('CIM2HiDpiV1::FontOrderPanel') < index('UIPanel::Fill'), 'Order visible runs after native visibility is known and before filling drawcalls'
    create=next(m for t in assembly.MainModule.Types if str(t.Name)=='UIWidget'
                        for m in t.Methods if str(m.Name)=='CreatePanel')
    create_calls=[str(i.Operand) for i in create.Body.Instructions]
    def creation_index(name):
        matches=[i for i,text in enumerate(create_calls) if name in text]
        assert len(matches)==1,(name,matches)
        return matches[0]
    assert creation_index('UIWidget::CheckLayer') < creation_index('CIM2HiDpiV1::FontInitialMaterial') < creation_index('UIPanel::AddWidget'), 'Select ready font material before initial native panel membership'
    initial=creation_index('CIM2HiDpiV1::FontInitialMaterial')
    add=creation_index('UIPanel::AddWidget')
    assert any(str(i.OpCode)=='stfld' and str(i.Operand)=='UnityEngine.Material UIWidget::mMat' for i in list(create.Body.Instructions)[initial:add])
    assert any(str(i.OpCode)=='stfld' and str(i.Operand)=='UnityEngine.Texture UIWidget::mTex' for i in list(create.Body.Instructions)[initial:add])
    assert not any('UIWidget::set_material' in str(i.Operand) for i in create.Body.Instructions), 'Initial prebinding must not recurse through the membership setter'
    factory=next(m for t in assembly.MainModule.Types if str(t.Name)=='FloatingWindow'
                 for m in t.Methods if str(m.Name)=='CreateInstance' and m.Parameters.Count==3)
    bring=next(i for i in factory.Body.Instructions if 'FloatingWindow::BringToFront' in str(i.Operand))
    assert 'CIM2HiDpiV1::WindowFlash' in str(bring.Previous.Operand), 'A new HiDPI window must not play the native black-to-white flash'
    returned=next((i for i in factory.Body.Instructions if 'CIM2HiDpiV1::SettingsWindow' in str(i.Operand)),None)
    assert returned is not None, 'Create settings controls before the new window is returned, before its first frame'
    assert 'FloatingWindow' == str(returned.Operand.ReturnType), 'Preserve the returned native window'
    camera=next(t for t in assembly.MainModule.Types if str(t.Name)=='UICamera')
    for name in ('OnApplicationFocus','OnApplicationPause'):
        callback=next((m for m in camera.Methods if str(m.Name)==name),None)
        assert callback is not None, 'Use the registered native UICamera script for '+name
        assert any('CIM2HiDpiV1::FontDisplayRestored' in str(i.Operand) for i in callback.Body.Instructions)
    print('PASS first-frame panel provider / visibility / fill sequence')
finally:
    assembly.Dispose()

# Recreate the exact released helper/hooks, then exercise ordinary upgrade and
# removal. This guards saved v0.2.5 DLLs rather than a synthetic lookalike.
import base64,zlib
from unittest.mock import patch
from System import Array,Byte
from System.IO import MemoryStream
import hidpi_patch as hp
import hidpi_legacy_v025 as release025
import hidpi_legacy_v026 as release026
import hidpi_legacy_window_text_v1 as window_text_preview
import hidpi_legacy_surface_load_v1 as surface_load_preview
import hidpi_legacy_refresh_v1 as refresh_preview
import hidpi_legacy_refresh_v2 as flash_preview
import hidpi_legacy_refresh_v3 as settings_preview

for old,label in [(release025,'v0.2.5'),(refresh_preview,'first refresh preview'),(flash_preview,'window flash preview'),(settings_preview,'settings first-frame preview'),(release026,'v0.2.6'),(window_text_preview,'window/text preview d877845'),(surface_load_preview,'Surface load preview 66b344e')]:
    def released_template():
        stream=MemoryStream(Array[Byte](zlib.decompress(base64.b64decode(old.COMPRESSED_BLOB))))
        return AssemblyDefinition.ReadAssembly(stream),stream
    assembly=AssemblyDefinition.ReadAssembly(str(ROOT/'data/test_Assembly-CSharp.dll'))
    try:
        native=hp._canonical(hp._snapshot(assembly.MainModule))
        with patch.object(hp,'SPECS',old.SPECS),patch.object(hp,'_template',released_template):
            hp._install(assembly.MainModule)
        assert hp.read_component_info(assembly.MainModule)=={'enabled':True,'requires_upgrade':True}
        from Mono.Cecil.Cil import OpCodes
        for key in [('UIPanel','AddWidget'),('UIWidget','CreatePanel')]:
            method=hp._targets(assembly.MainModule)[key]
            first=method.Body.Instructions[0];opcode,operand=first.OpCode,first.Operand
            first.OpCode=OpCodes.Nop;first.Operand=None
            try:
                hp.read_component_info(assembly.MainModule)
            except RuntimeError:pass
            else:raise AssertionError('Legacy upgrade accepted changed native method: '+str(key))
            finally:first.OpCode=opcode;first.Operand=operand
        hp.apply(assembly.MainModule,{'enabled':False})
        assert hp._canonical(hp._snapshot(assembly.MainModule))==native, 'Legacy removal must preserve native CreatePanel exactly'
        with patch.object(hp,'SPECS',old.SPECS),patch.object(hp,'_template',released_template):
            hp._install(assembly.MainModule)
        hp.apply(assembly.MainModule,{'enabled':True})
        assert hp.read_component_info(assembly.MainModule)=={'enabled':True,'requires_upgrade':False}
        hp.apply(assembly.MainModule,{'enabled':False})
        assert hp._canonical(hp._snapshot(assembly.MainModule))==native
        print('PASS exact '+label+' upgrade and native removal')
    finally:
        assembly.Dispose()
