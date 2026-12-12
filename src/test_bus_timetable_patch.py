"""Verify closed helper contracts and exception-safe original-method inspection."""
from pathlib import Path
import os
import sys

ROOT = Path(__file__).resolve().parents[1]
sys.path[:0] = [str(ROOT), str(ROOT / 'src')]
import clr
clr.AddReference(str(ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition
from Mono.Cecil.Cil import Instruction, OpCodes
from bus_timetable_patch import inspect, inspect_version, apply, contracts, _types, native_view, _targets, _method_contract, TARGETS, LEGACY_CONTRACTS, PRE_DEPOT_DISPLAY_CONTRACTS
from bus_hook_signatures import OWNED, NATIVE


def rejected(module):
    try:
        inspect(module)
    except RuntimeError:
        return
    raise AssertionError('Changed nested runtime was accepted')


def check_previous_release(path):
    from transit_budget import candidate_percent
    from transit_install import installed_transit_settings

    assembly = AssemblyDefinition.ReadAssembly(str(path))
    try:
        module = assembly.MainModule
        version = inspect_version(module)
        assert version in ('0.3.4', 'previous-display')
        holders = LEGACY_CONTRACTS if version == '0.3.4' else PRE_DEPOT_DISPLAY_CONTRACTS
        holder_name, = (name for name in holders if name in _types(module))
        previous_holders = {name for name in _types(module) if name.startswith('<PrivateImplementationDetails>')}
        old_bus_roots = {name for name in _types(module) if name.startswith('CIM2.Bus.')}
        holder = _types(module)[holder_name]
        field = holder.Fields[0]
        original_name = field.Name
        field.Name = str(original_name) + '_tampered'
        try:
            rejected(module)
        finally:
            field.Name = original_name
        with native_view(module):
            assert holder_name not in _types(module)
            assert not old_bus_roots.intersection(_types(module))
            routing = installed_transit_settings(module), candidate_percent(module)
        assert previous_holders.issubset(_types(module))
        assert apply(module, True)
        assert inspect_version(module) == 'current'
        assert holder_name not in _types(module)
        assert 'CIM2.Bus.BusTimetableDefaultMenu' not in _types(module)
        with native_view(module):
            assert (installed_transit_settings(module), candidate_percent(module)) == routing
        assert not apply(module, True)
    finally:
        assembly.Dispose()
    if path.with_suffix(path.suffix + '.cim2mod.json').is_file():
        from assembly_editor import AssemblyEditor

        editor = AssemblyEditor(path)
        try:
            assert editor.prepare_bus_timetable_inspection()
            assert editor._bus_timetable_requires_upgrade
        finally:
            editor.close()


def main():
    previous = os.environ.get('CIMOD_PREVIOUS_TIMETABLE_DLL')
    if previous:
        check_previous_release(Path(previous))
    assert {('TimetableDialog', 'OnCustomizeOK', 1), ('TimetableDialog', 'OnCustomizeCancel', 0)}.issubset(set(TARGETS)), 'Native train-customization return hooks are missing'
    assembly = AssemblyDefinition.ReadAssembly(str(ROOT / 'data/test_Assembly-CSharp.dll'))
    try:
        module = assembly.MainModule
        original = {key: _method_contract(m) for key, m in _targets(module).items()}
        original_access = {str(m.FullName): int(m.Attributes) for t in _types(module).values()
                           for m in list(t.Fields) + list(t.Methods)}
        assert not inspect(module)
        assert apply(module, True)
        from depot_vehicle_display import display_sites
        assert len(display_sites(module, installed=True)) == 3
        with native_view(module):
            assert len(display_sites(module, installed=False)) == 3
        assert len(display_sites(module, installed=True)) == 3
        assert not apply(module, True)
        assert inspect(module)
        provider = _types(module)['CIM2.Bus.BusGameAdapter']
        entitlement = next(m for m in provider.Methods if str(m.Name) == 'HasCustomMetro')
        assert any(str(getattr(i.Operand, 'Name', '')) == 'OwnItem' for i in entitlement.Body.Instructions), 'Native metro entitlement check is not bound'
        assert any(str(i.Operand) == 'cim2.custom_metro' for i in entitlement.Body.Instructions)
        before = contracts(module, OWNED)
        # Nested cursor/UI/save state is executable product code too.
        nested = next(t for n, t in _types(module).items()
                      if n.startswith('CIM2.Bus.') and t.IsNested and any(m.HasBody for m in t.Methods))
        method = next(m for m in nested.Methods if m.HasBody)
        nop = Instruction.Create(OpCodes.Nop)
        method.Body.GetILProcessor().InsertBefore(method.Body.Instructions[0], nop)
        try:
            rejected(module)
        finally:
            method.Body.Instructions.Remove(nop)
        assert inspect(module)
        # An exception from another component inspector must not leave bus detached.
        try:
            with native_view(module):
                assert {key: _method_contract(m) for key, m in _targets(module).items()} == NATIVE
                with native_view(module):
                    assert not any(n.startswith('CIM2.Bus.') for n in _types(module))
                raise LookupError('Injected inspector failure')
        except LookupError:
            pass
        assert contracts(module, OWNED) == before
        assert inspect(module)
        assert apply(module, False)
        assert not apply(module, False)
        assert {key: _method_contract(m) for key, m in _targets(module).items()} == original
        assert {str(m.FullName): int(m.Attributes) for t in _types(module).values()
                for m in list(t.Fields) + list(t.Methods)} == original_access
    finally:
        assembly.Dispose()
    print('PASS install/idempotence/remove, nested code rejection and exception-safe native inspection')


if __name__ == '__main__':
    main()
