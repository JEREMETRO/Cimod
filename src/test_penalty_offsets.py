"""Verify the four TickIdle constants have distinct meanings and repair policy."""
from pathlib import Path
import shutil
from cim2_modifier import AssemblyEditor, sha256, EXPECTED_ASSEMBLY_SHA256
import dnfile
from dncil.cil.body.reader import read_method_body_from_bytes

ROOT = Path(__file__).resolve().parents[1]
target = ROOT / "jobs" / "test_workspace" / "Managed" / "PenaltyOffsetsSmoke.dll"
target.parent.mkdir(parents=True, exist_ok=True)
shutil.copy2(ROOT / "data" / "test_Assembly-CSharp.dll", target)
target.with_suffix(target.suffix + ".cim2mod.json").unlink(missing_ok=True)
assert sha256(target) == EXPECTED_ASSEMBLY_SHA256
editor = AssemblyEditor(target)
editor.patch_group_penalty(819200)
editor.write()
pe = dnfile.dnPE(str(target))
citizen = next(t for t in pe.net.mdtables.TypeDef if str(t.TypeName) == "CitizenData")
tick = next(m.row for m in citizen.MethodList if str(m.row.Name) == "TickIdle")
body = read_method_body_from_bytes(pe.get_data(tick.Rva, 200000))
values = {int(i.offset): int(getattr(i.operand, "value", i.operand))
          for i in body.instructions if i.mnemonic == "ldc.i4" and int(i.offset) in (0x21A, 0x427, 0x64B, 0x892)}
assert values == {0x21A: 819200, 0x427: 102400, 0x64B: 102400, 0x892: 102400}, values
print("penalty offset roles and repair policy: passed")
print(values)
print("Steam game directory was not written.")
