"""Shared real-DLL transit regression cases; each caller has a bounded workload."""
from pathlib import Path
import json
import shutil
import subprocess
import sys

import cim2_modifier as mod

ROOT = Path(__file__).resolve().parents[1]
NATIVE_ENTRY = ROOT / 'src/test_transit_independent.py'


def native_execute(path, maximum, strength=256):
    """Keep the build's DLL/max/[strength] CLR execution contract."""
    import clr
    from System import Array
    from System.Reflection import Assembly, BindingFlags
    from System.Runtime.Serialization import FormatterServices
    Assembly.LoadFrom(r'D:\Program Files (x86)\Steam\steamapps\common\Cities in Motion 2\CIM2_Data\Managed\UnityEngine.dll')
    path = Path(path).resolve()
    asm = Assembly.LoadFile(str(path))
    flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static
    assert int(asm.GetType('CIM2ArrivalMargin').GetMethod('SearchLimit', flags).Invoke(None, None)) == strength
    new = FormatterServices.GetUninitializedObject
    segment = asm.GetType('PathManager+Segment')
    transport = asm.GetType('TransportPathSegment')
    action = asm.GetType('PathManager+PathFindAction')
    item = asm.GetType('PathManager+PathFindAction+SegmentItem')

    def put(obj, name, value):
        owner = obj.GetType()
        while owner:
            field = owner.GetField(name, flags)
            if field is not None:
                field.SetValue(obj, value)
                return
            owner = owner.BaseType
        raise AssertionError(name)

    def arr(owner, values):
        result = Array.CreateInstance(owner, len(values))
        for index, value in enumerate(values):
            result.SetValue(value, index)
        return result

    def execute(count):
        nodes = []
        for _ in range(count):
            node = new(transport)
            line = new(asm.GetType('LineData'))
            put(node, 'm_groupObject', line)
            put(node, 'm_line', line)
            if nodes:
                put(node, 'm_connectedFrom', arr(segment, [nodes[-1]]))
            nodes.append(node)
        task, start, end = new(action), new(item), new(item)
        put(start, 'm_segment', nodes[0])
        put(end, 'm_segment', nodes[-1])
        put(task, 'm_startSegments', arr(item, [start]))
        put(task, 'm_endSegments', arr(item, [end]))
        layer = new(asm.GetType('PathManager+Layer'))
        put(layer, 'm_priorityBuffer', arr(segment, [None] * 1024))
        action.GetMethod('Execute', flags).Invoke(task, [layer])
        result = action.GetField('m_result', flags).GetValue(task)
        assert (result is not None) == (maximum == 0 or count <= maximum), (maximum, count)
        if result is not None:
            assert list(result) == nodes

    for count in (1, 2, 3):
        execute(count)
    print('Actual native Execute: maximum', maximum, 'verified for 1, 2 and 3 lines', flush=True)
    (path.parent / 'independent_transit_result.json').write_text(json.dumps({
        'ok': True, 'dll_sha256': mod.sha256(path), 'maximum': maximum}), encoding='utf-8')


def daily_code(path):
    import clr
    clr.AddReference(str(ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
    from Mono.Cecil import AssemblyDefinition
    assembly = AssemblyDefinition.ReadAssembly(str(path))
    try:
        citizen = next(owner for owner in assembly.MainModule.Types if str(owner.Name) == 'CitizenData')
        return {str(method.Name): [(str(ins.OpCode), str(ins.Operand)) for ins in method.Body.Instructions]
                for method in citizen.Methods if str(method.Name) in ('TickInit', mod.PREPARE_HELPER_NAME)}
    finally:
        assembly.Dispose()


def fresh_target(label):
    out = ROOT / 'jobs/test_workspace' / label
    out.mkdir(parents=True, exist_ok=True)
    target = out / 'Assembly-CSharp.dll'
    shutil.copy2(ROOT / 'data/test_Assembly-CSharp.dll', target)
    target.with_suffix('.dll.cim2mod.json').unlink(missing_ok=True)
    return out, target


def run_configurations(cases, label, initial=None):
    from qt_test_support import RealEditorWindow
    out, target = fresh_target(label)
    original = daily_code(target)
    if initial is not None:
        maximum, strength = initial
        editor = mod.AssemblyEditor(target)
        try:
            editor.patch_transit_options(max_lines=maximum, transit_service_enabled=False,
                                         transit_search_strength=strength)
        finally:
            editor.close()
        assert daily_code(target) == original, 'Initial transit fixture changed native daily-plan code'
    with RealEditorWindow(out / 'backups') as ui:
        ui.read(target)
        assert not ui.errors, ui.errors
        if initial is not None:
            assert ui.session.snapshot.values['transit.max_lines_enabled'] == bool(initial[0])
            assert ui.session.snapshot.values['transit.max_lines'] == initial[0]
            assert ui.session.snapshot.values['transit.search_strength'] == initial[1]
        ui.session.set_value('transit.service_enabled', False)
        for maximum, strength in cases:
            ui.session.set_value('transit.search_strength', str(strength))
            ui.session.set_value('transit.max_lines_enabled', bool(maximum))
            ui.session.set_value('transit.max_lines', str(maximum or 2))
            ui.save()
            assert not ui.errors, ui.errors
            editor = mod.AssemblyEditor(target)
            try:
                settings = editor.schedule_settings()
                assert settings['max_lines'] == maximum and not settings['enabled']
                assert settings['transit_search_strength'] == strength
            finally:
                editor.close()
            ui.read(target)
            assert not ui.errors, ui.errors
            assert ui.session.current_value('transit.max_lines_enabled') == bool(maximum)
            assert ui.session.current_value('transit.max_lines') == (maximum or 2)
            assert not ui.session.snapshot.values['daily.enabled']
            assert ui.session.current_value('transit.search_strength') == strength
            assert daily_code(target) == original, 'Transit-only save changed native daily-plan code'
            subprocess.run([sys.executable, str(NATIVE_ENTRY), str(target), str(maximum), str(strength)],
                           check=True, cwd=ROOT, timeout=60)
    print('PASS Qt transit configurations:', cases, flush=True)


def run_daily_and_invalid():
    from qt_test_support import RealEditorWindow
    out, target = fresh_target('transit-independent-daily')
    # Match the previous monolithic test's last configuration before checking
    # boundaries and preservation of an already installed daily-plan component.
    editor = mod.AssemblyEditor(target)
    try:
        editor.patch_transit_options(max_lines=2, transit_service_enabled=False, transit_search_strength=4096)
    finally:
        editor.close()
    sidecar = target.with_suffix('.dll.cim2mod.json')
    for invalid in (0, 4097):
        before = target.read_bytes(), sidecar.read_bytes()
        editor = mod.AssemblyEditor(target)
        try:
            try:
                editor.patch_transit_options(transit_search_strength=invalid)
            except ValueError:
                pass
            else:
                raise AssertionError('Invalid strength accepted')
        finally:
            editor.close()
        assert (target.read_bytes(), sidecar.read_bytes()) == before
    editor = mod.AssemblyEditor(target)
    try:
        editor.patch_daily_plan_schedule(morning_minutes=455, evening_supplement_percent=37)
    finally:
        editor.close()
    before = daily_code(target)
    with RealEditorWindow(out / 'backups') as ui:
        ui.read(target)
        assert not ui.errors, ui.errors
        ui.session.set_value('transit.max_lines_enabled', True)
        ui.session.set_value('transit.max_lines', '1')
        ui.save()
        assert not ui.errors, ui.errors
        assert daily_code(target) == before
        editor = mod.AssemblyEditor(target)
        try:
            settings = editor.schedule_settings()
            assert settings['enabled'] and settings['morning_minutes'] == 455
            assert settings['evening_supplement_percent'] == 37 and settings['max_lines'] == 1
        finally:
            editor.close()
    print('PASS Qt daily code, hidden value 37 and invalid strength boundaries preserved', flush=True)
