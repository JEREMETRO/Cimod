"""Reversible, verified NGUI display adaptation. No simulation or save hooks."""
import base64
import hashlib
import json
from pathlib import Path

HELPER = 'CIM2HiDpiV1'
FONT_RESOURCE_PREFIX = 'CIM2.HiDPI.Font.'
SOURCE_SANS_OPTIONS_VERSION = 8
IBM_PLEX_OPTIONS_VERSION = 9
IBM_PLEX_BASELINE_VERSION = 10
IBM_PLEX_MIXED_LINES_VERSION = 11
RELEASE_025_VERSION = 12
REFRESH_PREVIEW_VERSION = 13
WINDOW_FLASH_PREVIEW_VERSION = 14
SETTINGS_PREVIEW_VERSION = 15
RELEASE_026_VERSION = 16
WINDOW_TEXT_PREVIEW_VERSION = 17
SURFACE_LOAD_PREVIEW_VERSION = 18
PACING_PREVIEW_VERSION = 19
NATURAL_PREVIEW_VERSION = 20
NATURAL_BOUNDS_PREVIEW_VERSION = 21
RELEASE_027_VERSION = 22
RELEASE_028_QUICK_VERSION = 23
SPECS = {
    ('UIRoot','Update'): ('Height',),
    ('UIOrthoCamera','Update'): ('Height',),
    ('FloatingWindow','CreateInstance'): ('Width','Height','^WindowFlash','@EndSettingsWindow'),
    ('FloatingWindow','CheckBounds'): ('Width','Height'),
    ('TooltipWindow','Update'): ('Width','Height','Mouse'),
    ('TooltipWindow','SetTransformPos'): ('Width','Height'),
    ('BackgroundScaler','Update'): ('Width','Height'),
    ('CreditsScroller','OnEnable'): ('Height',),
    ('CreditsScroller','Update'): ('Height',),
    ('SelectionPanel','CreateInstance'): ('Width','Height'),
    ('ViewBar','OpenGraphPanel'): ('Width','Height'),
    ('UIPanel','UpdateTransformMatrix'): ('Width','Height','CameraWidth','CameraHeight'),
    ('UIPanel','UpdateDrawcalls'): ('Width','Height','@EndFontOrderDraws'),
    ('UIPanel','LateUpdate'): ('@FontPreparePanel','@FontOrderPanel'),
    ('UIPanel','AddWidget'): ('@FontPanelSourcesChanged',),
    ('UIPanel','RemoveWidget'): ('@FontPanelSourcesChanged',),
    ('UILabel','set_font'): ('@FontLabelSourcesChanged',),
    ('UIWidget','CreatePanel'): ('@FontInitialMaterial',),
    ('UIFont','Print'): ('@FontPrint',),
    ('UILabel','OnFill'): ('@FontBeginLabel','~LayoutPrint','FontTextEffect','@EndFontDrawLabel'),
    ('UILabel','get_processedText'): ('~LayoutWrap',),
    ('UILabel','get_relativeSize'): ('@FontRelativeSize','~LayoutMeasure'),
    ('UIInput','UpdateLabel'): ('~LayoutInputWrap',),
    ('UITextList','Add'): ('~LayoutTextListWrap',),
    ('UICamera','Update'): ('@FontTick','^FocusCallbacks'),
    ('UIWidget','get_mainTexture'): ('@EndHudOriginalTexture',),
    ('UIAtlas','get_texture'): ('@EndHudOriginalAtlasTexture',),
    ('UIWidget','WriteToBuffers'): ('@HudRemapBuffers',),
    ('StopObject','LateUpdate'): ('^HudPixelScale',),
    ('DepotObject','LateUpdate'): ('^HudPixelScale',),
    ('TransportObject','LateUpdate'): ('^HudPixelScale',),
    ('HudOrganizer','LateUpdate'): ('^HudScreenSize',),
    ('SettingsDialog','Start'): ('@EndSettingsAttach',),
    ('SettingsDialog','ApplySettings'): ('DisplayFullscreen','DisplaySetResolution','@EndSettingsCommit'),
    ('SettingsDialog','Update'): ('@SettingsUpdate',),
    ('SettingsDialog','OnDestroy'): ('@SettingsDetach',),
    ('SettingsManager','Awake'): ('DisplayFullscreen','DisplaySetResolution','@EndDisplayInitialize'),
}
FOCUS_METHODS={('UICamera','OnApplicationFocus'),('UICamera','OnApplicationPause')}
PANEL_SOURCE_METHODS={('UIPanel','AddWidget'),('UIPanel','RemoveWidget'),('UILabel','set_font'),('UIWidget','CreatePanel')}
DISPLAY_SOURCE_METHODS={('SettingsManager','Awake')}
ORIGINAL = {
    'Width': 'System.Int32 UnityEngine.Screen::get_width()',
    'Height': 'System.Int32 UnityEngine.Screen::get_height()',
    'Mouse': 'UnityEngine.Vector3 UnityEngine.Input::get_mousePosition()',
    'CameraWidth': 'System.Single UnityEngine.Camera::get_pixelWidth()',
    'CameraHeight': 'System.Single UnityEngine.Camera::get_pixelHeight()',
    'FontTextEffect': 'UILabel/Effect UILabel::get_effectStyle()',
    'DisplayFullscreen': 'System.Boolean UnityEngine.Screen::get_fullScreen()',
    'DisplaySetResolution': 'System.Void UnityEngine.Screen::SetResolution(System.Int32,System.Int32,System.Boolean,System.Int32)',
}


def _template():
    from hidpi_runtime_blob import BLOB, SOURCE_SHA256, FONT_SHA256
    for name, digest in SOURCE_SHA256.items():
        path = Path(__file__).parent/'runtime'/name
        if path.is_file() and hashlib.sha256(path.read_bytes()).hexdigest() != digest:
            raise RuntimeError('Stale HiDPI runtime source: '+name)
    for name, digest in FONT_SHA256.items():
        path = Path(__file__).parent/'runtime/fonts'/name
        if path.is_file() and hashlib.sha256(path.read_bytes()).hexdigest() != digest:
            raise RuntimeError('Stale HiDPI font resource: '+name)
    from System import Array, Byte
    from System.IO import MemoryStream
    from Mono.Cecil import AssemblyDefinition
    stream = MemoryStream(Array[Byte](base64.b64decode(BLOB)))
    return AssemblyDefinition.ReadAssembly(stream), stream


def _targets(module):
    found = {}
    for t in module.Types:
        for m in t.Methods:
            key = (str(t.Name),str(m.Name))
            if key in FOCUS_METHODS:
                if key in found:raise RuntimeError('Ambiguous HiDPI focus callback')
                found[key]=m
                continue
            if key not in SPECS or not m.HasBody: continue
            if key == ('FloatingWindow','CreateInstance') and m.Parameters.Count != 3: continue
            if key == ('SelectionPanel','CreateInstance') and m.Parameters.Count != 2: continue
            if key == ('UITextList','Add') and m.Parameters.Count != 2: continue
            if key in found: raise RuntimeError('Ambiguous HiDPI native method')
            found[key] = m
    if set(found)-FOCUS_METHODS != set(SPECS): raise RuntimeError('Missing HiDPI native method')
    return found


def _method_snapshot(m):
    from autosave_patch import fingerprint, method_shape, _type_ref
    if m.HasBody: return (method_shape(m), fingerprint(m))
    p = m.PInvokeInfo if m.HasPInvokeInfo else None
    return (int(m.Attributes),int(m.ImplAttributes),_type_ref(m.ReturnType),
            tuple(_type_ref(x.ParameterType) for x in m.Parameters),
            (int(p.Attributes),str(p.EntryPoint),str(p.Module.Name)) if p else None,
            bool(m.HasCustomAttributes),bool(m.HasGenericParameters))


def _snapshot(module):
    from autosave_patch import _prime, type_shape, type_header, walk
    _prime(module)
    targets = _targets(module)
    helpers=list(walk([t for t in module.Types if str(t.Name).startswith(HELPER)]))
    return {
        'methods': {str(m.FullName): _method_snapshot(m) for m in targets.values()},
        'types': {str(m.DeclaringType.FullName): type_header(m.DeclaringType) for m in targets.values()},
        'helper_types': {str(t.FullName): type_shape(t) for t in helpers},
        'helper_methods': {str(m.FullName): _method_snapshot(m) for t in helpers for m in t.Methods},
    }


def _canonical(value):
    return json.dumps(value, sort_keys=True, ensure_ascii=True)


def _legacy_version(module, actual=None):
    from hidpi_hook_signatures import NATIVE
    from hidpi_legacy_v1 import PATCHED, PREVIOUS_PATCHED, LIGHT_PATCHED, REGULAR_PATCHED, INK_PATCHED, SPACING_PATCHED, BOUNDS_PATCHED
    from hidpi_legacy_v1 import (SOURCE_SANS_OPTIONS_SHA256, IBM_PLEX_OPTIONS_SHA256,
                                 IBM_PLEX_BASELINE_SHA256, IBM_PLEX_MIXED_LINES_SHA256)
    value = _snapshot(module) if actual is None else actual
    actual = _canonical(value)
    from hidpi_legacy_v028_quick import SHA256 as RELEASE_028_QUICK_SHA256
    if hashlib.sha256(actual.encode('ascii')).hexdigest()==RELEASE_028_QUICK_SHA256:
        return RELEASE_028_QUICK_VERSION
    from hidpi_legacy_v027 import SHA256 as RELEASE_027_SHA256
    if hashlib.sha256(actual.encode('ascii')).hexdigest()==RELEASE_027_SHA256:
        return RELEASE_027_VERSION
    from hidpi_legacy_natural_bounds_v1 import SHA256 as NATURAL_BOUNDS_PREVIEW_SHA256
    if hashlib.sha256(actual.encode('ascii')).hexdigest()==NATURAL_BOUNDS_PREVIEW_SHA256:
        return NATURAL_BOUNDS_PREVIEW_VERSION
    from hidpi_legacy_natural_preview_v1 import SHA256 as NATURAL_PREVIEW_SHA256
    if hashlib.sha256(actual.encode('ascii')).hexdigest()==NATURAL_PREVIEW_SHA256:
        return NATURAL_PREVIEW_VERSION
    from hidpi_legacy_pacing_preview_v1 import SHA256 as PACING_PREVIEW_SHA256
    if hashlib.sha256(actual.encode('ascii')).hexdigest()==PACING_PREVIEW_SHA256:
        return PACING_PREVIEW_VERSION
    from hidpi_legacy_window_text_v1 import SHA256 as WINDOW_TEXT_PREVIEW_SHA256
    if hashlib.sha256(actual.encode('ascii')).hexdigest()==WINDOW_TEXT_PREVIEW_SHA256:
        return WINDOW_TEXT_PREVIEW_VERSION
    from hidpi_legacy_surface_load_v1 import SHA256 as SURFACE_LOAD_PREVIEW_SHA256
    if hashlib.sha256(actual.encode('ascii')).hexdigest()==SURFACE_LOAD_PREVIEW_SHA256:
        return SURFACE_LOAD_PREVIEW_VERSION
    earlier=dict(value);earlier['methods']=dict(value['methods']);earlier['types']=dict(value['types'])
    targets=_targets(module)
    for key in DISPLAY_SOURCE_METHODS:
        full=str(targets[key].FullName)
        if value['methods'].get(full)!=NATIVE['methods'].get(full):break
        earlier['methods'].pop(full,None)
        earlier['types'].pop(str(targets[key].DeclaringType.FullName),None)
    else:
        from hidpi_legacy_v026 import SHA256 as RELEASE_026_SHA256
        if hashlib.sha256(_canonical(earlier).encode('ascii')).hexdigest()==RELEASE_026_SHA256:
            return RELEASE_026_VERSION
    # Earlier released helpers did not hook membership/font changes. Recognize
    # their pinned contracts only when those newly tracked methods are native.
    previous=dict(earlier);previous['methods']=dict(earlier['methods'])
    for key in PANEL_SOURCE_METHODS:
        full=str(targets[key].FullName)
        if previous['methods'].get(full)!=NATIVE['methods'].get(full):break
        previous['methods'].pop(full,None)
    else:
        previous=_canonical(previous)
    digest = hashlib.sha256((previous if isinstance(previous,str) else _canonical(earlier)).encode('ascii')).hexdigest()
    from hidpi_legacy_v025 import SHA256 as RELEASE_025_SHA256
    if digest == RELEASE_025_SHA256:
        return RELEASE_025_VERSION
    from hidpi_legacy_refresh_v1 import SHA256 as REFRESH_PREVIEW_SHA256
    if digest == REFRESH_PREVIEW_SHA256:
        return REFRESH_PREVIEW_VERSION
    from hidpi_legacy_refresh_v2 import SHA256 as WINDOW_FLASH_PREVIEW_SHA256
    if digest == WINDOW_FLASH_PREVIEW_SHA256:
        return WINDOW_FLASH_PREVIEW_VERSION
    from hidpi_legacy_refresh_v3 import SHA256 as SETTINGS_PREVIEW_SHA256
    if digest == SETTINGS_PREVIEW_SHA256:
        return SETTINGS_PREVIEW_VERSION
    if digest == SOURCE_SANS_OPTIONS_SHA256:
        return SOURCE_SANS_OPTIONS_VERSION
    if digest == IBM_PLEX_OPTIONS_SHA256:
        return IBM_PLEX_OPTIONS_VERSION
    if digest == IBM_PLEX_BASELINE_SHA256:
        return IBM_PLEX_BASELINE_VERSION
    if digest == IBM_PLEX_MIXED_LINES_SHA256:
        return IBM_PLEX_MIXED_LINES_VERSION
    for version,contract in ((1,PATCHED),(2,PREVIOUS_PATCHED),(3,LIGHT_PATCHED),(4,REGULAR_PATCHED),(5,INK_PATCHED),(6,SPACING_PATCHED),(7,BOUNDS_PATCHED)):
        expected=dict(contract)
        expected['methods']=dict(contract['methods'])
        expected['types']=dict(contract['types'])
        for full,shape in NATIVE['methods'].items():
            if full not in expected['methods']:expected['methods'][full]=shape
        for full,shape in NATIVE['types'].items():
            if full not in expected['types']:expected['types'][full]=shape
        if actual==_canonical(expected):return version
    return 0


def requires_upgrade(module):
    return read_component_info(module)['requires_upgrade']


def read_settings(module):
    return {'enabled': read_component_info(module)['enabled']}


def _font_resources(module):
    return [resource for resource in module.Resources
            if str(resource.Name).startswith(FONT_RESOURCE_PREFIX)]


def _verify_font_resources(module, font_hashes):
    from Mono.Cecil import EmbeddedResource, ManifestResourceAttributes
    resources = _font_resources(module)
    expected = {FONT_RESOURCE_PREFIX+name: digest for name, digest in font_hashes.items()}
    if (len(resources) != len(expected)
            or {str(resource.Name) for resource in resources} != set(expected)
            or any(
        not isinstance(resource, EmbeddedResource)
        or resource.Attributes != ManifestResourceAttributes.Private
        or hashlib.sha256(bytes(resource.GetResourceData())).hexdigest() != expected.get(str(resource.Name))
        for resource in resources
    )):
        raise RuntimeError('Unknown HiDPI font resource')


def read_component_info(module):
    from hidpi_hook_signatures import NATIVE, PATCHED
    template, stream = _template(); template.Dispose(); stream.Dispose()
    helpers = [t for t in module.Types if str(t.Name).startswith(HELPER)]
    if helpers and (len(helpers) != 1 or str(helpers[0].Name) != HELPER):
        raise RuntimeError('Unknown HiDPI helper definition')
    enabled = bool(helpers)
    expected = PATCHED if enabled else NATIVE
    actual = _snapshot(module)
    version = _legacy_version(module, actual) if enabled and _canonical(actual) != _canonical(expected) else 0
    if _canonical(actual) != _canonical(expected) and not version:
        raise RuntimeError('Unknown HiDPI native/helper IL or metadata')
    font_hashes = {}
    if enabled and version in (0, IBM_PLEX_OPTIONS_VERSION, IBM_PLEX_BASELINE_VERSION, IBM_PLEX_MIXED_LINES_VERSION, RELEASE_025_VERSION, REFRESH_PREVIEW_VERSION, WINDOW_FLASH_PREVIEW_VERSION, SETTINGS_PREVIEW_VERSION, RELEASE_026_VERSION, RELEASE_027_VERSION, RELEASE_028_QUICK_VERSION, WINDOW_TEXT_PREVIEW_VERSION, SURFACE_LOAD_PREVIEW_VERSION, PACING_PREVIEW_VERSION, NATURAL_PREVIEW_VERSION,NATURAL_BOUNDS_PREVIEW_VERSION):
        from hidpi_runtime_blob import FONT_SHA256
        font_hashes = FONT_SHA256
    elif version == SOURCE_SANS_OPTIONS_VERSION:
        from hidpi_legacy_v1 import SOURCE_SANS_FONT_SHA256
        font_hashes = SOURCE_SANS_FONT_SHA256
    _verify_font_resources(module, font_hashes)
    allowed = set(_targets(module).values())
    from managed_inspection import candidate_methods
    candidates=set(candidate_methods(module,HELPER))
    from autosave_patch import walk
    for t in walk(module.Types):
        if str(t.FullName).startswith(HELPER): continue
        if HELPER in str(t.BaseType) or any(HELPER in str(f.FieldType) for f in t.Fields):
            raise RuntimeError('Unexpected HiDPI metadata reference')
        for m in t.Methods:
            if m not in candidates: continue
            if HELPER in str(m.ReturnType) or any(HELPER in str(p.ParameterType) for p in m.Parameters):
                raise RuntimeError('Unexpected HiDPI signature reference')
            if not m.HasBody: continue
            if any(HELPER in str(v.VariableType) for v in m.Body.Variables):
                raise RuntimeError('Unexpected HiDPI local reference')
            for i in m.Body.Instructions:
                if HELPER in str(i.Operand) and m not in allowed:
                    raise RuntimeError('Unexpected HiDPI helper caller')
    return {'enabled': enabled, 'requires_upgrade': bool(version)}


def _install(module):
    from runtime_import import merge_helper
    from Mono.Cecil.Cil import OpCodes as O
    template, stream = _template()
    try:
        from Mono.Cecil import EmbeddedResource
        helper = merge_helper(module,template,HELPER)
        for resource in _font_resources(template.MainModule):
            module.Resources.Add(EmbeddedResource(resource.Name,resource.Attributes,resource.GetResourceData()))
    finally: template.Dispose(); stream.Dispose()
    own = {str(m.Name):m for m in helper.Methods}
    for key, method in _targets(module).items():
        for ins in list(method.Body.Instructions):
            for name in SPECS[key]:
                if name.startswith(('@','^','~')):continue
                if str(ins.Operand) == ORIGINAL[name]:
                    if key[0]=='UIPanel':
                        from Mono.Cecil.Cil import Instruction as I
                        # Preserve the original instruction as the branch/EH
                        # anchor, then pass this panel alongside any camera.
                        ins.OpCode=O.Ldarg_0;ins.Operand=None
                        method.Body.GetILProcessor().InsertAfter(ins,I.Create(O.Call,own['Panel'+name]))
                    else:
                        ins.OpCode = O.Call; ins.Operand = own[name]
                    break
        for bridge in (name[1:] for name in SPECS[key] if name.startswith('@')):
            if bridge=='HudRemapBuffers':_hud_buffers_bridge(method,own)
            elif bridge=='FontInitialMaterial':_initial_material_bridge(method,own[bridge])
            elif bridge.startswith('End'):_end_bridge(method,own[bridge[3:]],bridge)
            else:_bridge(method,own[bridge],bridge)
        for directive in (name[1:] for name in SPECS[key] if name.startswith('^')):
            if directive=='FocusCallbacks':_focus_callbacks(module,own)
            else:_hud_values(method,own[directive],directive)
        for directive in (name[1:] for name in SPECS[key] if name.startswith('~')):
            _layout_calls(method,own,directive)
        if key[0]=='UIPanel':method.Body.MaxStackSize=max(method.Body.MaxStackSize+1,10)



_LAYOUT_ROLES={
    'LayoutWrap':('WrapText','FontWrapLabel',3,None),
    'LayoutMeasure':('CalculatePrintedSize','FontMeasureLabel',1,None),
    'LayoutPrint':('Print','FontLabelPrint',3,None),
    'LayoutInputWrap':('WrapText','FontWrapLabel',1,'label'),
    'LayoutTextListWrap':('WrapText','FontWrapLabel',1,'textLabel'),
}

def _focus_callbacks(module,own):
    from Mono.Cecil import MethodDefinition,MethodAttributes,ParameterDefinition,ParameterAttributes
    from Mono.Cecil.Cil import Instruction as I,OpCodes as O
    camera=next(t for t in module.Types if str(t.Name)=='UICamera')
    for name in ('OnApplicationFocus','OnApplicationPause'):
        if any(str(m.Name)==name for m in camera.Methods):raise RuntimeError('Unexpected HiDPI focus callback')
        method=MethodDefinition(name,MethodAttributes.Private|MethodAttributes.HideBySig,module.TypeSystem.Void)
        method.Parameters.Add(ParameterDefinition('focused' if name=='OnApplicationFocus' else 'paused',ParameterAttributes(0),module.TypeSystem.Boolean))
        end=I.Create(O.Ret)
        for ins in (I.Create(O.Ldarg_1),I.Create(O.Brfalse if name=='OnApplicationFocus' else O.Brtrue,end),
                    I.Create(O.Call,own['FontDisplayRestored']),end):method.Body.Instructions.Add(ins)
        method.Body.MaxStackSize=1
        camera.Methods.Add(method)

def _layout_calls(method,own,role):
    from Mono.Cecil.Cil import Instruction as I,OpCodes as O
    native,bridge,count,field=_LAYOUT_ROLES[role]
    sites=[i for i in method.Body.Instructions if str(getattr(getattr(i.Operand,'DeclaringType',None),'FullName',''))=='UIFont' and str(getattr(i.Operand,'Name',''))==native]
    if len(sites)!=count:raise RuntimeError('Unknown label layout call sites: '+role)
    il=method.Body.GetILProcessor()
    label_field=next((f for f in method.DeclaringType.Fields if str(f.Name)==field),None) if field else None
    if field and label_field is None:raise RuntimeError('Missing label owner: '+role)
    for site in sites:
        # Keep the incoming branch/EH anchor. Existing source/font arguments
        # stay on the stack while the explicit UILabel is appended.
        site.OpCode=O.Ldarg_0;site.Operand=None;tail=site
        if label_field is not None:
            load=I.Create(O.Ldfld,label_field);il.InsertAfter(tail,load);tail=load
        il.InsertAfter(tail,I.Create(O.Call,own[bridge]))
    method.Body.MaxStackSize=max(method.Body.MaxStackSize+2,12)

def _remove_layout_calls(method,role):
    from Mono.Cecil.Cil import OpCodes as O
    native,bridge,count,field=_LAYOUT_ROLES[role]
    sites=[i for i in method.Body.Instructions if str(getattr(getattr(i.Operand,'DeclaringType',None),'FullName',''))==HELPER and str(getattr(i.Operand,'Name',''))==bridge]
    if len(sites)!=count:raise RuntimeError('Missing label layout bridge: '+role)
    font=next(t for t in method.Module.Types if str(t.Name)=='UIFont')
    target=next(m for m in font.Methods if str(m.Name)==native)
    for site in sites:
        previous=site.Previous
        if field:
            if previous.OpCode!=O.Ldfld or str(previous.Operand.Name)!=field:raise RuntimeError('Moved label owner')
            anchor=previous.Previous
        else:anchor=previous
        if anchor.OpCode!=O.Ldarg_0:raise RuntimeError('Moved label layout bridge')
        anchor.OpCode=O.Callvirt;anchor.Operand=target
        if field:method.Body.Instructions.Remove(previous)
        method.Body.Instructions.Remove(site)


def _initial_material_anchor(method):
    from Mono.Cecil.Cil import OpCodes as O
    sites=[i for i in method.Body.Instructions if str(i.Operand)=='System.Void UIPanel::AddWidget(UIWidget)']
    if len(sites)!=1:raise RuntimeError('Unknown initial widget membership site')
    site=sites[0];anchor=site.Previous.Previous.Previous
    if (site.OpCode!=O.Callvirt or site.Previous.OpCode!=O.Ldarg_0
            or site.Previous.Previous.OpCode!=O.Ldfld
            or str(site.Previous.Previous.Operand)!='UIPanel UIWidget::mPanel'
            or anchor.OpCode!=O.Ldarg_0):
        raise RuntimeError('Moved initial widget membership site')
    return anchor


def _initial_material_bridge(method,target):
    from Mono.Cecil.Cil import Instruction as I,OpCodes as O,VariableDefinition
    anchor=_initial_material_anchor(method)
    # The native Find/CheckLayer path has an empty stack here. Binding before
    # the first AddWidget avoids the material setter's RemoveWidget/AddWidget.
    material=next(f for f in method.DeclaringType.Fields if str(f.Name)=='mMat')
    texture=next(f for f in method.DeclaringType.Fields if str(f.Name)=='mTex')
    setter=next(m for m in method.DeclaringType.Methods if str(m.Name)=='set_material')
    main_texture=next(i.Operand for i in setter.Body.Instructions if str(i.Operand)=='UnityEngine.Texture UnityEngine.Material::get_mainTexture()')
    temporary=VariableDefinition(material.FieldType);method.Body.Variables.Add(temporary)
    end=I.Create(O.Ldstr,'CIM2_HIDPI_BRIDGE_END:FontInitialMaterial')
    block=[I.Create(O.Ldstr,'CIM2_HIDPI_BRIDGE_BEGIN:FontInitialMaterial'),I.Create(O.Pop),
           I.Create(O.Ldarg_0),I.Create(O.Ldarg_0),I.Create(O.Ldfld,material),
           I.Create(O.Call,target),I.Create(O.Stloc,temporary),I.Create(O.Ldloc,temporary),I.Create(O.Brfalse,end),
           I.Create(O.Ldarg_0),I.Create(O.Ldloc,temporary),I.Create(O.Stfld,material),
           I.Create(O.Ldarg_0),I.Create(O.Ldloc,temporary),I.Create(O.Callvirt,main_texture),I.Create(O.Stfld,texture),end,I.Create(O.Pop)]
    il=method.Body.GetILProcessor()
    for ins in block:il.InsertBefore(anchor,ins)
    method.Body.MaxStackSize=max(method.Body.MaxStackSize,10)


def _bridge(method, target, name):
    from Mono.Cecil.Cil import Instruction as I, OpCodes as O
    begin=I.Create(O.Ldstr,'CIM2_HIDPI_BRIDGE_BEGIN:'+name)
    end=I.Create(O.Ldstr,'CIM2_HIDPI_BRIDGE_END:'+name)
    block=[begin,I.Create(O.Pop)]
    if name!='FontTick':block.append(I.Create(O.Ldarg_0))
    if name=='FontPrint':
        block.extend(I.Create(O.Ldarg,p) for p in method.Parameters)
    if name in ('FontPreparePanel','FontOrderPanel'):
        widgets=next(f for f in method.DeclaringType.Fields if str(f.Name)=='mWidgets')
        block.extend([I.Create(O.Ldarg_0),I.Create(O.Ldfld,widgets)])
    if name=='FontRelativeSize':
        from Mono.Cecil.Cil import VariableDefinition
        temporary=VariableDefinition(method.ReturnType);method.Body.Variables.Add(temporary)
        block.append(I.Create(O.Ldloca,temporary))
    block.append(I.Create(O.Call,target))
    if name=='FontPrint':block.extend([I.Create(O.Brfalse,end),I.Create(O.Ret)])
    if name=='FontRelativeSize':block.extend([I.Create(O.Brfalse,end),I.Create(O.Ldloc,temporary),I.Create(O.Ret)])
    block.extend([end,I.Create(O.Pop)])
    il=method.Body.GetILProcessor();anchor=method.Body.Instructions[0]
    if name=='FontOrderPanel' and '@FontPreparePanel' in SPECS[('UIPanel','LateUpdate')]:
        update=next(i for i in method.Body.Instructions if str(i.Operand)=='System.Void UIPanel::UpdateWidgets()')
        anchor=update.Next
    for ins in block:il.InsertBefore(anchor,ins)
    method.Body.MaxStackSize=max(method.Body.MaxStackSize,10)


def _end_bridge(method,target,name):
    from Mono.Cecil.Cil import Instruction as I, OpCodes as O
    anchor=method.Body.Instructions[method.Body.Instructions.Count-1]
    if anchor.OpCode!=O.Ret:raise RuntimeError('Unknown panel return')
    anchor.OpCode=O.Ldstr;anchor.Operand='CIM2_HIDPI_BRIDGE_BEGIN:'+name
    block=[I.Create(O.Pop)]
    if name in ('EndHudOriginalTexture','EndHudOriginalAtlasTexture','EndSettingsWindow'):
        from Mono.Cecil.Cil import VariableDefinition
        temporary=VariableDefinition(method.ReturnType);method.Body.Variables.Add(temporary)
        block.extend([I.Create(O.Stloc,temporary),I.Create(O.Ldarg_0),I.Create(O.Ldloc,temporary)])
    elif name!='EndDisplayInitialize':
        block.append(I.Create(O.Ldarg_0))
        if name=='EndFontDrawLabel':block.extend(I.Create(O.Ldarg,p) for p in method.Parameters)
    block.extend([I.Create(O.Call,target),I.Create(O.Ldstr,'CIM2_HIDPI_BRIDGE_END:'+name),I.Create(O.Pop),I.Create(O.Ret)])
    for ins in block:
        method.Body.Instructions.Add(ins)
    method.Body.MaxStackSize=max(method.Body.MaxStackSize,10)


def _hud_values(method,target,name):
    from Mono.Cecil.Cil import Instruction as I, OpCodes as O
    if name=='HudPixelScale':
        anchors=[ins for ins in method.Body.Instructions if ins.OpCode==O.Ldc_R4 and abs(float(ins.Operand)-0.019)<1e-8]
        count=1
    elif name=='WindowFlash':
        calls=[ins for ins in method.Body.Instructions if str(ins.Operand)=='System.Void FloatingWindow::BringToFront(System.Boolean)']
        anchors=[ins.Previous for ins in calls if ins.Previous.OpCode==O.Ldc_I4_1]
        count=1
    else:
        anchors=[ins for ins in method.Body.Instructions if ins.OpCode==O.Ldfld and str(ins.Operand)=='UnityEngine.Vector3 HudObject::m_screenSize']
        count=2
    if len(anchors)!=count:raise RuntimeError('Unknown HUD scale sites')
    il=method.Body.GetILProcessor()
    for anchor in anchors:il.InsertAfter(anchor,I.Create(O.Call,target))


def _hud_buffers_bridge(method,own):
    from Mono.Cecil.Cil import Instruction as I, OpCodes as O, VariableDefinition
    temporary=VariableDefinition(method.Module.TypeSystem.Int32);method.Body.Variables.Add(temporary)
    uv=method.Parameters[1]
    prefix=[I.Create(O.Ldstr,'CIM2_HIDPI_BRIDGE_BEGIN:HudRemapBuffers'),I.Create(O.Pop),
            I.Create(O.Ldarg,uv),I.Create(O.Call,own['HudBufferStart']),I.Create(O.Stloc,temporary),
            I.Create(O.Ldstr,'CIM2_HIDPI_BRIDGE_END:HudRemapBuffers'),I.Create(O.Pop)]
    first=method.Body.Instructions[0];il=method.Body.GetILProcessor()
    for ins in prefix:il.InsertBefore(first,ins)
    last=method.Body.Instructions[method.Body.Instructions.Count-1]
    if last.OpCode!=O.Ret:raise RuntimeError('Unknown widget buffer return')
    last.OpCode=O.Ldstr;last.Operand='CIM2_HIDPI_BRIDGE_BEGIN:EndHudRemapBuffers'
    for ins in [I.Create(O.Pop),I.Create(O.Ldarg_0),I.Create(O.Ldarg,uv),I.Create(O.Ldloc,temporary),
                I.Create(O.Call,own['HudRemapBuffers']),I.Create(O.Ldstr,'CIM2_HIDPI_BRIDGE_END:EndHudRemapBuffers'),I.Create(O.Pop),I.Create(O.Ret)]:
        method.Body.Instructions.Add(ins)
    method.Body.MaxStackSize=max(method.Body.MaxStackSize,10)


def _remove_bridge(method,name):
    from Mono.Cecil.Cil import OpCodes as O
    items=list(method.Body.Instructions)
    start='CIM2_HIDPI_BRIDGE_BEGIN:'+name;end='CIM2_HIDPI_BRIDGE_END:'+name
    if name.startswith('End'):
        index=next(i for i,ins in enumerate(items) if str(ins.Operand)==start)
        items[index].OpCode=O.Ret
        items[index].Operand=None
        for ins in items[index+1:]:method.Body.Instructions.Remove(ins)
        if name in ('EndHudOriginalTexture','EndHudOriginalAtlasTexture','EndHudRemapBuffers','EndSettingsWindow'):
            method.Body.Variables.RemoveAt(method.Body.Variables.Count-1)
        return
    if name not in ('FontOrderPanel','FontInitialMaterial') and str(items[0].Operand)!=start:raise RuntimeError('Moved HiDPI bridge')
    first=next(i for i,ins in enumerate(items) if str(ins.Operand)==start)
    index=next(i for i,ins in enumerate(items) if str(ins.Operand)==end)
    if name=='FontInitialMaterial' and items[index+2]!=_initial_material_anchor(method):
        raise RuntimeError('Moved initial material bridge')
    for ins in items[first:index+2]:method.Body.Instructions.Remove(ins)
    if name in ('FontRelativeSize','FontInitialMaterial'):method.Body.Variables.RemoveAt(method.Body.Variables.Count-1)


def _uninstall(module, legacy=False):
    from Mono.Cecil.Cil import OpCodes as O
    from Mono.Cecil import MethodReference, ParameterDefinition
    # Original references remain available through UnityEngine's assembly scope.
    helper = next(t for t in module.Types if str(t.Name) == HELPER)
    template, stream = _template()
    try:
        sources = {str(m.Name):m for t in template.MainModule.Types if str(t.Name)==HELPER for m in t.Methods}
        native = {}
        for name, full in ORIGINAL.items():
            if name=='FontTextEffect':
                label=next(t for t in module.Types if str(t.Name)=='UILabel')
                native[name]=next(m for m in label.Methods if str(m.Name)=='get_effectStyle')
                continue
            # Resolution submission is asynchronous and lives in WindowSubmit;
            # restore its exact Unity reference when removing any helper version.
            owner = sources['WindowSubmit' if name=='DisplaySetResolution' else name]
            # Camera methods read Scale() too; identify only the native getter.
            ref = next(i.Operand for i in owner.Body.Instructions if str(i.Operand)==full)
            native[name] = module.ImportReference(ref)
        for key, method in _targets(module).items():
            if key in FOCUS_METHODS:
                method.DeclaringType.Methods.Remove(method)
                continue
            if legacy and legacy<=SETTINGS_PREVIEW_VERSION and key in PANEL_SOURCE_METHODS:continue
            if legacy and legacy<=RELEASE_026_VERSION and key in DISPLAY_SOURCE_METHODS:continue
            if 0 < legacy < SOURCE_SANS_OPTIONS_VERSION and key[0]=='SettingsDialog': continue
            if legacy == 1 and key == ('UIAtlas','get_texture'): continue
            if not legacy or legacy>=6:
                for directive in (name[1:] for name in SPECS[key] if name.startswith('~')):
                    _remove_layout_calls(method,directive)
            for bridge in (name[1:] for name in SPECS[key] if name.startswith('@')):
                if legacy and legacy<=RELEASE_026_VERSION and bridge=='EndFontDrawLabel':continue
                if legacy and legacy<=WINDOW_FLASH_PREVIEW_VERSION and bridge=='EndSettingsWindow':continue
                if legacy and ((legacy<=RELEASE_025_VERSION and bridge=='FontPreparePanel') or (legacy<=6 and bridge=='FontRelativeSize')):continue
                if bridge=='HudRemapBuffers':_remove_bridge(method,'EndHudRemapBuffers')
                _remove_bridge(method,bridge)
            for ins in list(method.Body.Instructions):
                if str(getattr(getattr(ins.Operand,'DeclaringType',None),'FullName','')) == HELPER:
                    name = str(ins.Operand.Name)
                    if '^'+name in SPECS[key]:
                        method.Body.Instructions.Remove(ins)
                        continue
                    if key[0]=='UIPanel' and name.startswith('Panel'):
                        original=name[5:]
                        if original not in SPECS[key] or ins.Previous.OpCode!=O.Ldarg_0:raise RuntimeError('Unexpected panel getter')
                        ins.Previous.OpCode=O.Callvirt if original.startswith('Camera') else O.Call
                        ins.Previous.Operand=native[original]
                        method.Body.Instructions.Remove(ins)
                        continue
                    if name not in SPECS[key]: raise RuntimeError('Unexpected HiDPI hook')
                    ins.OpCode = O.Callvirt if name.startswith('Camera') else O.Call
                    ins.Operand = native[name]
        modules = {m.PInvokeInfo.Module for m in helper.Methods if m.HasPInvokeInfo}
        module.Types.Remove(helper)
        for resource in _font_resources(module): module.Resources.Remove(resource)
        from autosave_patch import walk
        used = {m.PInvokeInfo.Module for t in walk(module.Types) for m in t.Methods if m.HasPInvokeInfo}
        for ref in modules-used: module.ModuleReferences.Remove(ref)
    finally: template.Dispose(); stream.Dispose()


def apply(module, settings):
    if type(settings) is not dict or set(settings) != {'enabled'} or type(settings['enabled']) is not bool:
        raise ValueError('请检查标出的设置。')
    current = read_settings(module)
    legacy = _legacy_version(module) if current['enabled'] else 0
    if current == settings and not legacy: return
    if legacy:
        _uninstall(module, legacy=legacy)
        current = {'enabled': False}
    if settings['enabled']:
        _install(module)
    elif current['enabled']:
        _uninstall(module)
    if read_settings(module) != settings: raise RuntimeError('HiDPI installation readback differs')
