"""Non-destructive smoke test: copy the game assembly into this project."""
from pathlib import Path
import shutil
import tempfile
import cim2_modifier as modifier_module
from cim2_modifier import (
    AssemblyEditor,
    EXPECTED_ASSEMBLY_SHA256,
    GROUPS,
    GROUP_PENALTY_IL_OFFSETS,
    NON_TRANSIT_GROUP_PENALTY_IL_OFFSETS,
    TRANSIT_FIXED_OVERHEAD_IL_OFFSET,
    backup,
    patch_i32,
    restore,
    sha256,
)

ROOT = Path(__file__).resolve().parents[1]
TARGET = ROOT / "jobs" / "test_workspace" / "Managed" / "Assembly-CSharp.dll"

BASELINE = ROOT / "data" / "test_Assembly-CSharp.dll"
if not BASELINE.exists():
    raise SystemExit(f"archived test baseline not found: {BASELINE}")


def tick_idle_literal_values(editor):
    _, row = editor._method("CitizenData", "TickIdle")
    body = editor.read_method_body(editor.pe.get_data(row.Rva, 200000))
    instructions = {int(ins.offset): ins for ins in body.instructions}
    offsets = (*GROUP_PENALTY_IL_OFFSETS,
               *NON_TRANSIT_GROUP_PENALTY_IL_OFFSETS,
               TRANSIT_FIXED_OVERHEAD_IL_OFFSET)
    return {offset: int(getattr(instructions[offset].operand, "value", instructions[offset].operand))
            for offset in offsets}


def write_tick_idle_literal(editor, il_offset, value):
    _, row = editor._method("CitizenData", "TickIdle")
    body = editor.read_method_body(editor.pe.get_data(row.Rva, 200000))
    instructions = {int(ins.offset): ins for ins in body.instructions}
    assert instructions[il_offset].mnemonic == "ldc.i4"
    patch_i32(editor.data, editor.pe.get_offset_from_rva(row.Rva) + il_offset + 1, value)


def assert_only_transit_penalty_is_changed(editor, value):
    literals = tick_idle_literal_values(editor)
    assert literals[GROUP_PENALTY_IL_OFFSETS[0]] == value
    for offset in (*NON_TRANSIT_GROUP_PENALTY_IL_OFFSETS,
                   TRANSIT_FIXED_OVERHEAD_IL_OFFSET):
        assert literals[offset] == 102400, (offset, literals[offset])
TARGET.parent.mkdir(parents=True, exist_ok=True)
shutil.copy2(BASELINE, TARGET)
TARGET.with_suffix(TARGET.suffix + ".cim2mod.json").unlink(missing_ok=True)
assert sha256(TARGET) == EXPECTED_ASSEMBLY_SHA256
backup(TARGET)
editor = AssemblyEditor(TARGET)
defaults = editor.citizen_defaults()
changed = {key: list(values) for key, values in defaults.items()}
changed["TimeImportance"][0] = 9
editor.patch_citizen_weights(changed)
editor.patch_group_penalty(204800)
editor.write()
assert not TARGET.with_name(TARGET.name + ".cim2mod.tmp").exists()
assert not TARGET.with_suffix(TARGET.suffix + ".cim2mod.json.tmp").exists()
assert sha256(TARGET) != EXPECTED_ASSEMBLY_SHA256
editor2 = AssemblyEditor(TARGET)
assert editor2.citizen_values()["TimeImportance"][0] == 9
assert editor2.group_penalty() == 204800
assert_only_transit_penalty_is_changed(editor2, 204800)
changed["TimeImportance"][0] = 11
editor2.patch_citizen_weights(changed)
editor2.patch_group_penalty(307200)
editor2.write()
editor3 = AssemblyEditor(TARGET)
assert editor3.citizen_values()["TimeImportance"][0] == 11
assert editor3.group_penalty() == 307200
assert_only_transit_penalty_is_changed(editor3, 307200)
editor3.pe = None
del editor2, editor3
import gc; gc.collect()
print("two consecutive edits: citizen weight and group penalty passed")

# A trusted DLL produced by the old four-site editor is repaired on its next
# save, retaining the transit value while restoring the three unrelated sites.
legacy = TARGET.with_name("LegacyFourSiteGroupPenalty.dll")
shutil.copy2(BASELINE, legacy)
legacy.with_suffix(legacy.suffix + ".cim2mod.json").unlink(missing_ok=True)
legacy_editor = AssemblyEditor(legacy)
for offset in (*GROUP_PENALTY_IL_OFFSETS,
               *NON_TRANSIT_GROUP_PENALTY_IL_OFFSETS,
               TRANSIT_FIXED_OVERHEAD_IL_OFFSET):
    write_tick_idle_literal(legacy_editor, offset, 819200)
legacy_editor.write()
legacy_repair = AssemblyEditor(legacy)
assert tick_idle_literal_values(legacy_repair)[TRANSIT_FIXED_OVERHEAD_IL_OFFSET] == 819200
legacy_repair.patch_group_penalty(819200)
legacy_repair.write()
legacy_check = AssemblyEditor(legacy)
assert_only_transit_penalty_is_changed(legacy_check, 819200)
print("legacy four-site group penalty: repaired")

restore(TARGET)
assert sha256(TARGET) == EXPECTED_ASSEMBLY_SHA256
print("restore default: passed")
# Unknown edits and legacy delay assemblies must remain blocked.
unknown = bytearray(TARGET.read_bytes())
unknown[64] ^= 1
TARGET.write_bytes(unknown)
try:
    AssemblyEditor(TARGET)
except ValueError:
    gc.collect()
else:
    raise AssertionError("unknown assembly mutation was accepted")
shutil.copy2(BASELINE, TARGET)
assert sha256(TARGET) == EXPECTED_ASSEMBLY_SHA256
print("unknown assembly mutation: rejected")
print(f"copied test assembly: {TARGET}")
print(f"sha256: {sha256(TARGET)}")
print("Steam game directory was not written.")
