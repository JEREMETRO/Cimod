"""Non-destructive probability, persistence, and v6-upgrade tests for v7."""
from copy import deepcopy
import json
from pathlib import Path
import shutil

from cim2_modifier import (
    AssemblyEditor,
    CHAIN_BUILDER_HELPER_NAME,
    CHAIN_DAY_TYPES,
    CHAIN_PACK_HELPER_NAME,
    CHAIN_RECOMMENDED_BP,
    CHAIN_SELECTOR_HELPER_NAME,
    CHAIN_TEMPLATE_IDS,
    CHAIN_TEMPLATES,
    EXPECTED_ASSEMBLY_SHA256,
    GROUPS,
    PLAN_PATCH_VERSION,
    chain_row_metrics,
    pack_daily_plan,
    packaged_smoke_test,
    sha256,
    validate_chain_probabilities,
)

ROOT = Path(__file__).resolve().parents[1]
MANAGED = ROOT / "jobs" / "test_workspace" / "Managed"
MANAGED.mkdir(parents=True, exist_ok=True)

probabilities = validate_chain_probabilities(CHAIN_RECOMMENDED_BP)
for day in CHAIN_DAY_TYPES:
    for group in GROUPS:
        assert sum(probabilities[day][group].values()) == 10000
        if day != "friday":
            assert probabilities[day][group]["2331"] == 0
            assert probabilities[day][group]["242331"] == 0

for day in ("mon_thu", "friday"):
    for group in GROUPS[:4]:
        work, _repeated, _segments = chain_row_metrics(probabilities[day][group])
        assert work == 95
        if day == "friday":
            workday_repeated = (probabilities[day][group]["2331"]
                                + probabilities[day][group]["242331"]) / 100
            assert workday_repeated == (17 if group == "BusinessPeople" else 15)

for day in ("saturday", "sunday"):
    for group in GROUPS[:3]:
        assert probabilities[day][group]["0"] == 1000
assert probabilities["friday"]["Pensioner"]["0"] == 500
for day in ("mon_thu", "saturday", "sunday"):
    assert probabilities[day]["Pensioner"]["0"] == 1000

population = {
    "BlueCollar": 73529, "WhiteCollar": 74730, "Student": 31259,
    "BusinessPeople": 25213, "Pensioner": 24447, "Tourist": 9659,
}
totals = {}
for day in CHAIN_DAY_TYPES:
    totals[day] = sum(
        population[group] * float(chain_row_metrics(probabilities[day][group])[2])
        for group in GROUPS
    )
assert round(totals["mon_thu"]) == 602825
assert round(totals["friday"]) == 701803
assert round(totals["saturday"]) == 471677
assert round(totals["sunday"]) == 460457
assert 0.70 <= totals["saturday"] / totals["mon_thu"] <= 0.85
assert 0.70 <= totals["sunday"] / totals["mon_thu"] <= 0.85
assert abs(totals["saturday"] - totals["sunday"]) / totals["mon_thu"] <= 0.05
assert totals["friday"] / totals["mon_thu"] <= 1.20

bad = deepcopy(probabilities)
bad["sunday"]["Student"]["31"] -= 1
try:
    validate_chain_probabilities(bad)
except ValueError:
    pass
else:
    raise AssertionError("probability row below 100.00% was accepted")

for template_id in range(len(CHAIN_TEMPLATES)):
    for next_day in range(7):
        packed = pack_daily_plan(template_id, next_day)
        assert 0 < packed < 2 ** 32

# Template mode, weight edits, and transfer penalty must survive a second save.
target = MANAGED / "ChainPersistence.dll"
shutil.copy2(ROOT / "data" / "test_Assembly-CSharp.dll", target)
target.with_suffix(target.suffix + ".cim2mod.json").unlink(missing_ok=True)
editor = AssemblyEditor(target)
weights = editor.citizen_defaults()
weights["TimeImportance"][0] = 9
editor.patch_citizen_weights(weights)
editor.patch_group_penalty(819200)
editor.patch_daily_plan_schedule(chain_mode="template", chain_probabilities=probabilities)

reopened = AssemblyEditor(target)
assert reopened.citizen_values()["TimeImportance"][0] == 9
assert reopened.group_penalty() == 819200
settings = reopened.schedule_settings()
assert settings["chain_mode"] == "template"
assert settings["chain_probabilities"] == probabilities
custom = deepcopy(probabilities)
custom["mon_thu"]["BlueCollar"]["21"] -= 100
custom["mon_thu"]["BlueCollar"]["231"] += 100
reopened.patch_daily_plan_schedule(chain_mode="template", chain_probabilities=custom)
check = AssemblyEditor(target)
assert check.citizen_values()["TimeImportance"][0] == 9
assert check.group_penalty() == 819200
assert check.schedule_settings()["chain_probabilities"] == custom

# A malformed v7 sidecar is unknown input even when its DLL hash is current.
sidecar = target.with_suffix(target.suffix + ".cim2mod.json")
meta = json.loads(sidecar.read_text(encoding="utf-8"))
meta["plan_schedule"]["plan_chain_model"]["day_types"]["sunday"]["Student"]["31"] -= 1
sidecar.write_text(json.dumps(meta, ensure_ascii=False, indent=2), encoding="utf-8")
try:
    AssemblyEditor(target)
except ValueError:
    pass
else:
    raise AssertionError("malformed v7 sidecar was accepted")

# Upgrade the frozen, tested v6 output without changing weights or penalty.
v6_candidates = sorted((ROOT / "archive/history/original-layout").glob(
    "v6_usable_baseline_before_chain_v7_*/test_workspace/Managed/PreGenerateSmoke.dll"))
assert v6_candidates, "frozen v6 upgrade fixture is missing"
v6_source = v6_candidates[-1]
upgrade = MANAGED / "UpgradeV6ToV7.dll"
shutil.copy2(v6_source, upgrade)
shutil.copy2(v6_source.with_suffix(v6_source.suffix + ".cim2mod.json"),
             upgrade.with_suffix(upgrade.suffix + ".cim2mod.json"))
upgrade_editor = AssemblyEditor(upgrade)
before_weights = upgrade_editor.citizen_values()
before_penalty = upgrade_editor.group_penalty()
assert upgrade_editor.schedule_settings()["chain_mode"] == "original"
upgrade_editor.patch_daily_plan_schedule(chain_mode="template", chain_probabilities=probabilities)
upgrade_check = AssemblyEditor(upgrade)
assert upgrade_check.citizen_values() == before_weights
assert upgrade_check.group_penalty() == before_penalty
assert upgrade_check.schedule_settings()["chain_mode"] == "template"
upgrade_meta = json.loads(upgrade.with_suffix(upgrade.suffix + ".cim2mod.json").read_text(encoding="utf-8"))
assert upgrade_meta["plan_schedule"]["patch_version"] == PLAN_PATCH_VERSION

import dnfile
pe = dnfile.dnPE(str(upgrade))
citizen_type = next(t for t in pe.net.mdtables.TypeDef if str(t.TypeName) == "CitizenData")
method_names = {str(method.row.Name) for method in citizen_type.MethodList}
assert CHAIN_SELECTOR_HELPER_NAME in method_names
assert CHAIN_PACK_HELPER_NAME in method_names
assert CHAIN_BUILDER_HELPER_NAME in method_names
assert "CIM2_AdjustPlanDelay" not in method_names

# The packaged-app smoke path is constrained to a disposable test workspace.
smoke_dir = ROOT / "jobs" / "test_workspace" / "packaged_api"
smoke_dir.mkdir(parents=True, exist_ok=True)
smoke_target = smoke_dir / "Assembly-CSharp.dll"
shutil.copy2(ROOT / "data" / "test_Assembly-CSharp.dll", smoke_target)
smoke_target.with_suffix(smoke_target.suffix + ".cim2mod.json").unlink(missing_ok=True)
for suffix in ('', '.cim2mod.json'):
    shutil.copy2(str(ROOT / 'data/fixtures/GameRuntimeSource.dll') + suffix,
                 str(smoke_target.with_name('GameRuntimeSource.dll')) + suffix)
smoke_result = packaged_smoke_test(smoke_target)
assert smoke_result["ok"] is True
assert smoke_result["patch_version"] == PLAN_PATCH_VERSION
assert smoke_result["chain_mode"] == "template"
assert smoke_result["unified"]["verified_settings"]["fixes.pov_camera"] is True
baseline = Path(smoke_result["backup_root"]) / f"AllFeatures.dll.{EXPECTED_ASSEMBLY_SHA256[:16]}.bak"
assert sha256(baseline) == EXPECTED_ASSEMBLY_SHA256
for mode, walk in (("Walking", True), ("Classic", False)):
    camera = smoke_result["camera_routes"][mode]
    assert camera["settings"]["transit.actual_walk"] is walk
    assert camera["settings"]["fixes.pov_camera"] is True
    assert camera["settings"]["simulation.enabled"] is True
    assert camera["settings"]["fixes.bus_timetable"] is True
    assert Path(camera["path"]).parent == smoke_dir
    assert sha256(Path(camera["path"])) == camera["sha256"]
try:
    packaged_smoke_test(ROOT / "data" / "test_Assembly-CSharp.dll")
except ValueError:
    pass
else:
    raise AssertionError("packaged smoke test accepted a path outside test_workspace")

print("v7 chain probabilities, totals, persistence, malformed-sidecar rejection, and v6 upgrade passed")
print("Steam game directory was not written.")
