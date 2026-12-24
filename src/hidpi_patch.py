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
RELEASE_029_VERSION = 24
PRE_ALLOCATION_PREVIEW_VERSION = 25
PRE_EXACT_TIME_PREVIEW_VERSION = 26
PRE_STOP_FORMAT_VERSION = 27
PRE_NO_REDIRTY_VERSION = 28
PRE_WINDOW_FIT_VERSION = 29
PRE_WINDOW_FIT_SHA256 = 'e89abf63952aa691bfa10c7e35bcaf93084ae4df5e06646a71341f87cb887255'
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
    ('UIPanel','GetChangeFlag'): (),
    ('Locale','FormatTimeHourMin'): (),
    ('Locale','FormatPercentage'): (),
    ('InfoTool','FormatObjectInfo'): (),
    ('UIPanel','UpdateDrawcalls'): ('Width','Height','@EndFontOrderDraws'),
    ('UIPanel','LateUpdate'): ('@FontPreparePanel','@FontOrderPanel'),
    ('UIPanel','AddWidget'): ('@FontPanelSourcesChanged',),
    ('UIPanel','RemoveWidget'): ('@FontPanelSourcesChanged',),
    ('UIGeometry','ApplyTransform'): ('@GeometryApplyVertices',),
    ('UIDrawCall','Set'): ('GeometryBoundsAlreadyUpdated',),
    ('UILabel','set_font'): ('@FontLabelSourcesChanged',),
    ('UIWidget','CreatePanel'): ('@FontInitialMaterial',),
    ('UIFont','Print'): ('@FontPrint',),
    ('UILabel','OnFill'): ('@FontBeginLabel','~LayoutPrint','FontTextEffect','@EndFontDrawLabel'),
    ('UILabel','get_processedText'): ('~LayoutWrap',),
    ('UILabel','get_relativeSize'): ('@FontRelativeSize','~LayoutMeasure'),
    ('UIInput','UpdateLabel'): ('~LayoutInputWrap',),
    ('UITextList','Add'): ('~LayoutTextListWrap',),
    ('UICamera','Update'): ('@FontTick','^FocusCallbacks'),
    ('UICamera','FindCameraForLayer'): (),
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
GEOMETRY_METHODS={('UIGeometry','ApplyTransform'),('UIDrawCall','Set')}
CAMERA_REGISTRY_METHODS={('UICamera','FindCameraForLayer')}
NODE_DISPOSAL_METHODS={('UIPanel','GetChangeFlag')}
LOCALE_FORMAT_METHODS={('Locale','FormatTimeHourMin'),('Locale','FormatPercentage')}
STOP_FORMAT_METHODS={('InfoTool','FormatObjectInfo')}
ALLOCATION_OPTIMIZATION_METHODS=NODE_DISPOSAL_METHODS|LOCALE_FORMAT_METHODS
PRE_STOP_OPTIMIZATION_METHODS=GEOMETRY_METHODS|CAMERA_REGISTRY_METHODS|ALLOCATION_OPTIMIZATION_METHODS
OPTIMIZATION_METHODS=PRE_STOP_OPTIMIZATION_METHODS|STOP_FORMAT_METHODS
ORIGINAL = {
    'Width': 'System.Int32 UnityEngine.Screen::get_width()',
    'Height': 'System.Int32 UnityEngine.Screen::get_height()',
    'Mouse': 'UnityEngine.Vector3 UnityEngine.Input::get_mousePosition()',
    'CameraWidth': 'System.Single UnityEngine.Camera::get_pixelWidth()',
    'CameraHeight': 'System.Single UnityEngine.Camera::get_pixelHeight()',
    'FontTextEffect': 'UILabel/Effect UILabel::get_effectStyle()',
    'DisplayFullscreen': 'System.Boolean UnityEngine.Screen::get_fullScreen()',
    'DisplaySetResolution': 'System.Void UnityEngine.Screen::SetResolution(System.Int32,System.Int32,System.Boolean,System.Int32)',
    'GeometryBoundsAlreadyUpdated': 'System.Void UnityEngine.Mesh::RecalculateBounds()',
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


def _mesh_set_snapshot(method):
    from ui_mesh_patch import HELPER as UI_HELPER,install_ui_mesh_capacity,remove_ui_mesh_capacity,_hidpi_bounds_call
    if not any(str(m.Name)==UI_HELPER for m in method.DeclaringType.Methods):
        return _method_snapshot(method)
    # Validate the independent capacity repair before projecting it out. This
    # internal check omits only the outer HiDPI guard, avoiding recursive reads.
    if not install_ui_mesh_capacity(method.Module,_inspect_only=True,_skip_hidpi_guard=True):
        raise RuntimeError('Unknown UI mesh capacity repair')
    from System.IO import MemoryStream
    from Mono.Cecil import AssemblyDefinition
    from Mono.Cecil.Cil import OpCodes as O
    stream=MemoryStream();copy=None
    try:
        method.Module.Assembly.Write(stream);stream.Position=0
        copy=AssemblyDefinition.ReadAssembly(stream)
        target=next(m for m in copy.MainModule.GetType('UIDrawCall').Methods if str(m.Name)=='Set')
        hook=_hidpi_bounds_call(target)
        if hook is not None:
            saved=hook.Operand
            helper=copy.MainModule.GetType(HELPER)
            native=[] if helper is None else [m for m in helper.Methods if str(m.Name)=='GeometryNativeBounds']
            references=[] if len(native)!=1 else [i.Operand for i in native[0].Body.Instructions if str(i.Operand)==ORIGINAL['GeometryBoundsAlreadyUpdated']]
            if len(references)!=1:raise RuntimeError('Missing HiDPI native bounds reference')
            reference=references[0]
            hook.OpCode=O.Callvirt;hook.Operand=reference
        remove_ui_mesh_capacity(copy.MainModule)
        if hook is not None:hook.OpCode=O.Call;hook.Operand=saved
        return _method_snapshot(target)
    finally:
        if copy is not None:copy.Dispose()
        stream.Dispose()


def _snapshot(module):
    from autosave_patch import _prime, type_shape, type_header, walk, _type_ref, _operand_ref
    from depot_vehicle_display import native_display
    _prime(module)
    targets = _targets(module)
    helpers=list(walk([t for t in module.Types if str(t.Name).startswith(HELPER)]))
    with native_display(module):
        methods = {str(m.FullName): _mesh_set_snapshot(m) if str(m.DeclaringType.Name)=='UIDrawCall' else _method_snapshot(m)
                   for m in targets.values()}
    result = {
        'methods': methods,
        'types': {str(m.DeclaringType.FullName): type_header(m.DeclaringType) for m in targets.values()},
        'helper_types': {str(t.FullName): type_shape(t) for t in helpers},
        'helper_methods': {str(m.FullName): _method_snapshot(m) for t in helpers for m in t.Methods},
    }
    identity = [t for t in helpers if str(t.FullName)==HELPER+'/FontLabelIdentityComparer']
    if identity:
        # Preserve immutable snapshots of older helpers, while validating the
        # executable interface targets introduced by the label reference cache.
        result['label_identity_contract'] = [
            (str(t.FullName), tuple(_type_ref(i.InterfaceType) for i in t.Interfaces),
             {str(m.FullName): tuple(_operand_ref(o) for o in m.Overrides)
              for m in t.Methods if m.HasOverrides}) for t in identity
        ]
    return result


def _canonical(value):
    return json.dumps(value, sort_keys=True, ensure_ascii=True)


def _project_native_optimizations(value, targets, keys, native):
    remaining_types={key[0] for key in SPECS if key not in keys}
    projected=dict(value, methods=dict(value['methods']), types=dict(value['types']))
    for key in keys:
        full=str(targets[key].FullName)
        if (value['methods'].get(full)!=native['methods'].get(full)
                or value['types'].get(key[0])!=native['types'].get(key[0])):
            return None
        projected['methods'].pop(full)
        if key[0] not in remaining_types:projected['types'].pop(key[0],None)
    return projected


def _legacy_version(module, actual=None):
    from hidpi_hook_signatures import NATIVE
    from hidpi_legacy_v1 import PATCHED, PREVIOUS_PATCHED, LIGHT_PATCHED, REGULAR_PATCHED, INK_PATCHED, SPACING_PATCHED, BOUNDS_PATCHED
    from hidpi_legacy_v1 import (SOURCE_SANS_OPTIONS_SHA256, IBM_PLEX_OPTIONS_SHA256,
                                 IBM_PLEX_BASELINE_SHA256, IBM_PLEX_MIXED_LINES_SHA256)
    value = _snapshot(module) if actual is None else actual
    from hidpi_legacy_allocation_preview_v1 import (SHA256 as PRE_ALLOCATION_PREVIEW_SHA256,
                                                     PRE_EXACT_TIME_SHA256, PRE_STOP_FORMAT_SHA256,
                                                     PRE_NO_REDIRTY_SHA256)
    full_digest=hashlib.sha256(_canonical(value).encode('ascii')).hexdigest()
    if full_digest==PRE_WINDOW_FIT_SHA256:
        return PRE_WINDOW_FIT_VERSION
    if full_digest==PRE_NO_REDIRTY_SHA256:
        return PRE_NO_REDIRTY_VERSION
    targets=_targets(module)
    value=_project_native_optimizations(value,targets,STOP_FORMAT_METHODS,NATIVE)
    if value is None:return 0
    if hashlib.sha256(_canonical(value).encode('ascii')).hexdigest()==PRE_STOP_FORMAT_SHA256:
        return PRE_STOP_FORMAT_VERSION
    if hashlib.sha256(_canonical(value).encode('ascii')).hexdigest()==PRE_EXACT_TIME_SHA256:
        return PRE_EXACT_TIME_PREVIEW_VERSION
    allocation_legacy=_project_native_optimizations(value,targets,ALLOCATION_OPTIMIZATION_METHODS,NATIVE)
    if allocation_legacy is None:return 0
    if hashlib.sha256(_canonical(allocation_legacy).encode('ascii')).hexdigest()==PRE_ALLOCATION_PREVIEW_SHA256:
        return PRE_ALLOCATION_PREVIEW_VERSION
    # Older releases also left the geometry and camera disposal targets native.
    value=_project_native_optimizations(value,targets,PRE_STOP_OPTIMIZATION_METHODS,NATIVE)
    if value is None:return 0
    legacy_types={key[0] for key in SPECS if key not in OPTIMIZATION_METHODS}
    actual = _canonical(value)
    from hidpi_legacy_v029 import SHA256 as RELEASE_029_SHA256
    if hashlib.sha256(actual.encode('ascii')).hexdigest()==RELEASE_029_SHA256:
        return RELEASE_029_VERSION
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
        for key in OPTIMIZATION_METHODS:
            expected['methods'].pop(str(targets[key].FullName),None)
            if key[0] not in legacy_types:expected['types'].pop(key[0],None)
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
    if enabled and version in (0, IBM_PLEX_OPTIONS_VERSION, IBM_PLEX_BASELINE_VERSION, IBM_PLEX_MIXED_LINES_VERSION, RELEASE_025_VERSION, REFRESH_PREVIEW_VERSION, WINDOW_FLASH_PREVIEW_VERSION, SETTINGS_PREVIEW_VERSION, RELEASE_026_VERSION, RELEASE_027_VERSION, RELEASE_028_QUICK_VERSION, RELEASE_029_VERSION, WINDOW_TEXT_PREVIEW_VERSION, SURFACE_LOAD_PREVIEW_VERSION, PACING_PREVIEW_VERSION, NATURAL_PREVIEW_VERSION,NATURAL_BOUNDS_PREVIEW_VERSION,PRE_ALLOCATION_PREVIEW_VERSION,PRE_EXACT_TIME_PREVIEW_VERSION,PRE_STOP_FORMAT_VERSION,PRE_NO_REDIRTY_VERSION,PRE_WINDOW_FIT_VERSION):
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


def _enumerator_dispose(method, enabled, signature, local_index, enumerator):
    from Mono.Cecil.Cil import OpCodes as O
    if str(method.FullName)!=signature:
        raise RuntimeError('Unknown UI enumerator method')
    body=method.Body
    if body.Variables.Count!=5 or body.ExceptionHandlers.Count!=1:
        raise RuntimeError('Unknown UI enumerator locals or handlers')
    handler=body.ExceptionHandlers[0]
    load=handler.HandlerStart
    prefix=load.Next
    call=prefix.Next
    local=body.Variables[local_index]
    if (str(handler.HandlerType)!='Finally' or str(local.VariableType)!=enumerator
            or str(prefix.Operand)!=enumerator or call.OpCode!=O.Callvirt
            or str(call.Operand)!='System.Void System.IDisposable::Dispose()'
            or call.Next.OpCode!=O.Endfinally):
        raise RuntimeError('Unknown UI enumerator disposal')
    native_load=O.Ldloc_2 if local_index==2 else O.Ldloc_S
    native_operand=None if local_index==2 else local
    native=load.OpCode==native_load and load.Operand==native_operand and prefix.OpCode==O.Box
    unboxed=load.OpCode==O.Ldloca_S and load.Operand==local and prefix.OpCode==O.Constrained
    if not (native or unboxed):raise RuntimeError('Unknown UI enumerator disposal instructions')
    load.OpCode=O.Ldloca_S if enabled else native_load
    load.Operand=local if enabled else native_operand
    prefix.OpCode=O.Constrained if enabled else O.Box


def _camera_registry_dispose(method, enabled):
    _enumerator_dispose(method,enabled,'UICamera UICamera::FindCameraForLayer(System.Int32)',2,
                        'System.Collections.Generic.List`1/Enumerator<UICamera>')


def _node_dispose(method, enabled):
    _enumerator_dispose(method,enabled,'System.Int32 UIPanel::GetChangeFlag(UINode)',4,
                        'System.Collections.Generic.List`1/Enumerator<UINode>')


def _locale_formats(method, bridges, enabled):
    from Mono.Cecil.Cil import Instruction as I, OpCodes as O, VariableDefinition
    name=str(method.Name)
    if str(method.FullName)!=f'System.String Locale::{name}(System.Int32)' or ('Locale',name) not in LOCALE_FORMAT_METHODS:
        raise RuntimeError('Unknown locale format method')
    body=method.Body
    if body.Variables.Count!=(2 if enabled else 3) or body.ExceptionHandlers.Count!=1:
        raise RuntimeError('Unknown locale format locals or handlers')
    handler=body.ExceptionHandlers[0]
    if str(handler.HandlerType)!='Finally':
        raise RuntimeError('Missing locale culture restoration')
    culture=body.Variables[0].VariableType
    if str(culture)!='System.Globalization.CultureInfo':
        raise RuntimeError('Unknown locale culture local')
    setter='System.Void System.Threading.Thread::set_CurrentCulture(System.Globalization.CultureInfo)'
    one=name=='FormatPercentage'
    format_call='System.String System.String::Format(System.String,System.Object'+('' if one else ',System.Object')+')'
    specs=(('LocaleSelectCulture',setter,O.Ldloca_S,O.Callvirt),
           ('LocaleFormatOne' if one else 'LocaleFormatTwo',format_call,O.Ldloc_S,O.Call),
           ('LocaleRestoreCulture',setter,O.Ldloc_S,O.Callvirt))
    items=list(body.Instructions)
    proc=body.GetILProcessor()
    if enabled:
        select, restore=[i for i in items if i.OpCode==O.Callvirt and str(i.Operand)==setter]
        formatter,=[i for i in items if i.OpCode==O.Call and str(i.Operand)==format_call]
        if (select.Previous.OpCode!=O.Ldfld or str(select.Previous.Operand)!=
                'System.Globalization.CultureInfo Locale::m_currentCultureInfo'
                or restore.Next.OpCode!=O.Endfinally):
            raise RuntimeError('Unknown locale culture switch')
        local=VariableDefinition(culture)
        body.Variables.Add(local)
        for point,(bridge,_,load,_) in zip((select,formatter,restore),specs):
            point.OpCode=load
            point.Operand=local
            proc.InsertAfter(point,I.Create(O.Call,bridges[bridge]))
        body.MaxStackSize=max(4,body.MaxStackSize)
        return
    local=body.Variables[2]
    if str(local.VariableType)!=str(culture):
        raise RuntimeError('Unknown locale provider local')
    for bridge,original,load,call in specs:
        definition=bridges[bridge]
        hook,=[i for i in items if i.OpCode==O.Call and str(i.Operand)==str(definition.FullName)]
        point=hook.Previous
        if point.OpCode!=load or point.Operand!=local:
            raise RuntimeError('Unexpected locale provider call')
        native,=[i.Operand for i in definition.Body.Instructions if str(i.Operand)==original]
        point.OpCode=call
        point.Operand=method.Module.ImportReference(native)
        proc.Remove(hook)
    body.Variables.RemoveAt(2)


def _stop_formats(method, bridges, enabled):
    from Mono.Cecil.Cil import OpCodes as O
    if (str(method.DeclaringType.Name), str(method.Name)) not in STOP_FORMAT_METHODS:
        raise RuntimeError('Unknown stop info format method')
    one='System.String System.String::Format(System.String,System.Object)'
    two='System.String System.String::Format(System.String,System.Object,System.Object)'
    # Offsets in the pinned untouched method. None of the substitutions
    # changes the instruction width, stack, locals or branch targets.
    sites=((0x007b,two,'StopFormatTwo'),(0x00bd,one,'StopFormatOne'),(0x01e0,one,'StopFormatOne'))
    indexed={i.Offset:i for i in method.Body.Instructions}
    replacements=[]
    for offset, native, bridge in sites:
        definition=bridges[bridge]
        call=indexed.get(offset)
        expected=native if enabled else str(definition.FullName)
        if call is None or call.OpCode!=O.Call or str(call.Operand)!=expected:
            raise RuntimeError('Unknown stop info format call')
        if enabled:
            replacement=definition
        else:
            original=next(i.Operand for i in definition.Body.Instructions
                          if i.OpCode==O.Call and str(i.Operand)==native)
            replacement=method.Module.ImportReference(original)
        replacements.append((call,replacement))
    for call,replacement in replacements:
        call.Operand=replacement


def _install(module):
    from classic_display_import import merge_helper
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
        if key in CAMERA_REGISTRY_METHODS:
            _camera_registry_dispose(method,True)
            continue
        if key in NODE_DISPOSAL_METHODS:
            _node_dispose(method,True)
            continue
        if key in LOCALE_FORMAT_METHODS:
            _locale_formats(method,own,True)
            continue
        if key in STOP_FORMAT_METHODS:
            _stop_formats(method,own,True)
            continue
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
            elif bridge=='GeometryApplyVertices':_geometry_vertices_bridge(method,own[bridge])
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


def _geometry_vertices_bridge(method,target):
    from Mono.Cecil.Cil import Instruction as I,OpCodes as O
    items=list(method.Body.Instructions)
    iterator,=[x for x in items if str(getattr(x.Operand,'Name',''))=='GetEnumerator']
    anchor=iterator.Previous.Previous
    if len(method.Body.ExceptionHandlers)!=1 or anchor.OpCode!=O.Ldarg_0:
        raise RuntimeError('Unknown native geometry loop')
    finish=method.Body.ExceptionHandlers[0].HandlerEnd
    fields={str(f.Name):f for f in method.DeclaringType.Fields}
    block=[I.Create(O.Ldstr,'CIM2_HIDPI_BRIDGE_BEGIN:GeometryApplyVertices'),I.Create(O.Pop),
           I.Create(O.Ldarg_0),I.Create(O.Ldfld,fields['verts']),
           I.Create(O.Ldarg_0),I.Create(O.Ldfld,fields['mRtpVerts']),I.Create(O.Ldarg_1),
           I.Create(O.Call,target),I.Create(O.Br,finish),
           I.Create(O.Ldstr,'CIM2_HIDPI_BRIDGE_END:GeometryApplyVertices'),I.Create(O.Pop)]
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
    if name not in ('FontOrderPanel','FontInitialMaterial','GeometryApplyVertices') and str(items[0].Operand)!=start:raise RuntimeError('Moved HiDPI bridge')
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
            owner = sources['WindowSubmit' if name=='DisplaySetResolution' else 'GeometryNativeBounds' if name=='GeometryBoundsAlreadyUpdated' else name]
            # Camera methods read Scale() too; identify only the native getter.
            ref = next(i.Operand for i in owner.Body.Instructions if str(i.Operand)==full)
            native[name] = module.ImportReference(ref)
        legacy_native=set(STOP_FORMAT_METHODS) if 0<legacy<PRE_NO_REDIRTY_VERSION else set()
        if legacy==PRE_ALLOCATION_PREVIEW_VERSION:
            legacy_native|=ALLOCATION_OPTIMIZATION_METHODS
        elif 0<legacy<PRE_ALLOCATION_PREVIEW_VERSION:
            legacy_native|=PRE_STOP_OPTIMIZATION_METHODS
        for key, method in _targets(module).items():
            if key in legacy_native:continue
            if key in CAMERA_REGISTRY_METHODS:
                _camera_registry_dispose(method,False)
                continue
            if key in NODE_DISPOSAL_METHODS:
                _node_dispose(method,False)
                continue
            if key in LOCALE_FORMAT_METHODS:
                _locale_formats(method,sources,False)
                continue
            if key in STOP_FORMAT_METHODS:
                _stop_formats(method,sources,False)
                continue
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
                    ins.OpCode = O.Callvirt if name.startswith('Camera') or name=='GeometryBoundsAlreadyUpdated' else O.Call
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
    info = read_component_info(module)
    current = {'enabled':info['enabled']}
    legacy = _legacy_version(module) if info['requires_upgrade'] else 0
    if current == settings and not legacy: return
    if legacy:
        _uninstall(module, legacy=legacy)
        current = {'enabled': False}
    if settings['enabled']:
        _install(module)
    elif current['enabled']:
        _uninstall(module)
    if read_settings(module) != settings: raise RuntimeError('HiDPI installation readback differs')
