"""Pure settings constants and reference functions; no GUI or CLR imports."""
from __future__ import annotations

import math
from decimal import Decimal
from pathlib import Path

EXPECTED_ASSEMBLY_SHA256 = "2BD1CA1353C228FBBCC04DF2355D9CBC545F29DDD06EC1C10A6DD62D7BFDA4D2"
# CitizenData.TickIdle + 0x021A is the public-transport PathFindAction
# group-switch penalty.  The same literal also appears in the car and walking
# constructors, where RoadPathSegment supplies a null m_groupObject, and at
# +0x0892 as the fixed public-transport time/length overhead.  Those three
# operands are different settings and must remain at the original 102400.
GROUP_PENALTY_IL_OFFSETS = (0x021A,)
NON_TRANSIT_GROUP_PENALTY_IL_OFFSETS = (0x0427, 0x064B)
TRANSIT_FIXED_OVERHEAD_IL_OFFSET = 0x0892
PREPARE_HELPER_NAME = "CIM2_PrepareDailyPlan"
CHAIN_SELECTOR_HELPER_NAME = "CIM2_SelectDailyTemplate"
CHAIN_PACK_HELPER_NAME = "CIM2_PackDailyTemplate"
CHAIN_BUILDER_HELPER_NAME = "CIM2_BuildDailyPlanFromTemplate"
MAX_LINES_HELPER_NAME = "CIM2_PathWithinMaxLines"
TRANSIT_SERVICE_HELPER_NAME = "CIM2_IsLineOperating"
TRANSIT_CANDIDATE_HELPER_NAME = "CIM2_PathWithinServiceHours"
PLAN_PATCH_VERSION = 12
TRANSIT_TIME_MULTIPLIER_DEFAULT = 7
TRANSIT_SERVICE_GAP_DEFAULT = 180
TRANSIT_FIRST_DEPARTURE_BUFFER_DEFAULT = 60
ACTIVITY_PROBABILITY_DEFAULTS = {
    "weekday_work": 9,
    "weekend_work": 2,
    "leisure_branch_1": 9,
    "leisure_branch_2": 7,
    "leisure_branch_3": 5,
    "second_leisure_roll": 2,
}
PLAN_DEFAULTS = {
    "morning_minutes": 7 * 60 + 30,
    "evening_minutes": 17 * 60,
    "leisure_minutes": 12 * 60,
    "new_citizen_cutoff_minutes": 9 * 60,
    "pregen_end_minutes": 5 * 60 + 30,
    # Same statistical unit for all three formulas: estimated one-standard-
    # deviation of the generated plan time, in minutes. Native values round
    # to 105, 182, and 105 minutes respectively.
    "morning_dispersion_minutes": round(32 ** 3 / (3 * math.sqrt(3) * 60)),
    "leisure_dispersion_minutes": round(128 * 256 / (3 * 60)),
    "evening_dispersion_minutes": round(32 ** 3 / (3 * math.sqrt(3) * 60)),
    # Evening top-up is deliberately disabled in the v1 schedule runtime;
    # this cap is persisted so it can be enabled safely in a future runtime.
    "evening_supplement_percent": 0,
}
PLAN_SENTINEL_FLOOR = 2_000_000_000
DEFAULT_GAME_ROOT = Path(r"D:\Program Files (x86)\Steam\steamapps\common\Cities in Motion 2")
from app_paths import PROJECT_ROOT, RESOURCE_ROOT, BACKUP_ROOT

GROUPS = ["BlueCollar", "WhiteCollar", "Student", "BusinessPeople", "Pensioner", "Tourist"]
GROUP_LABELS = {
    "BlueCollar": "蓝领", "WhiteCollar": "白领", "Student": "学生",
    "BusinessPeople": "商务人士", "Pensioner": "退休人员", "Tourist": "游客",
}

CHAIN_TEMPLATES = {
    "0": (),
    "31": (3, 1),
    "331": (3, 3, 1),
    "3331": (3, 3, 3, 1),
    "21": (2, 1),
    "231": (2, 3, 1),
    "2421": (2, 4, 2, 1),
    "24231": (2, 4, 2, 3, 1),
    "2331": (2, 3, 3, 1),
    "242331": (2, 4, 2, 3, 3, 1),
}
CHAIN_TEMPLATE_NAMES = {
    "0": "当天不出行",
    "31": "休闲、回家",
    "331": "连续两次休闲、回家",
    "3331": "连续三次休闲、回家",
    "21": "工作/上学、回家",
    "231": "工作、休闲、回家",
    "2421": "工作、第二类活动、返回工作、回家",
    "24231": "工作、第二类活动、返回工作、休闲、回家",
    "2331": "工作后连续两次休闲、回家",
    "242331": "日间第二类活动后再连续两次休闲、回家",
}
CHAIN_TEMPLATE_IDS = {name: index for index, name in enumerate(CHAIN_TEMPLATES)}
CHAIN_DAY_TYPES = ("mon_thu", "friday", "saturday", "sunday")
CHAIN_DAY_LABELS = {
    "mon_thu": "周一至周四",
    "friday": "周五",
    "saturday": "周六",
    "sunday": "周日",
}
CHAIN_DAY_TEMPLATES = {
    "mon_thu": tuple(name for name in CHAIN_TEMPLATES if name not in ("2331", "242331")),
    "friday": tuple(CHAIN_TEMPLATES),
    "saturday": tuple(name for name in CHAIN_TEMPLATES if name not in ("2331", "242331")),
    "sunday": tuple(name for name in CHAIN_TEMPLATES if name not in ("2331", "242331")),
}

# Percentages from the approved v7 plan, stored as integer basis points.
_CHAIN_RECOMMENDED_PERCENT = {
    "mon_thu": {
        "BlueCollar": {"0": 2, "31": 2, "331": 1, "21": 64, "231": 14, "2421": 13, "24231": 4},
        "WhiteCollar": {"0": 2, "31": 2, "331": 1, "21": 59, "231": 18, "2421": 14, "24231": 4},
        "Student": {"0": 2, "31": 2, "331": 1, "21": 68, "231": 18, "2421": 5, "24231": 4},
        "BusinessPeople": {"0": 2, "31": 2, "331": 1, "21": 46, "231": 23, "2421": 18, "24231": 8},
        "Pensioner": {"0": 10, "31": 45, "331": 35, "3331": 10},
        "Tourist": {"0": 5, "31": 25, "331": 50, "3331": 20},
    },
    "friday": {
        "BlueCollar": {"0": 2, "31": 2, "331": 1, "21": 41, "231": 24, "2421": 10, "24231": 5, "2331": 12, "242331": 3},
        "WhiteCollar": {"0": 2, "31": 2, "331": 1, "21": 36, "231": 26, "2421": 11, "24231": 7, "2331": 12, "242331": 3},
        "Student": {"0": 2, "31": 2, "331": 1, "21": 45, "231": 26, "2421": 4, "24231": 5, "2331": 12, "242331": 3},
        "BusinessPeople": {"0": 2, "31": 2, "331": 1, "21": 27, "231": 28, "2421": 12, "24231": 11, "2331": 13, "242331": 4},
        "Pensioner": {"0": 5, "31": 40, "331": 40, "3331": 15},
        "Tourist": {"0": 5, "31": 20, "331": 50, "3331": 25},
    },
    "saturday": {
        "BlueCollar": {"0": 10, "31": 60, "331": 10, "21": 15, "231": 3, "2421": 1, "24231": 1},
        "WhiteCollar": {"0": 10, "31": 65, "331": 10, "21": 11, "231": 3, "2421": 1},
        "Student": {"0": 10, "31": 75, "331": 10, "21": 4, "231": 1},
        "BusinessPeople": {"0": 10, "31": 50, "331": 15, "21": 15, "231": 5, "2421": 3, "24231": 2},
        "Pensioner": {"0": 10, "31": 82, "331": 8},
        "Tourist": {"0": 5, "31": 70, "331": 20, "3331": 5},
    },
    "sunday": {
        "BlueCollar": {"0": 10, "31": 70, "331": 10, "21": 8, "231": 2},
        "WhiteCollar": {"0": 10, "31": 75, "331": 10, "21": 4, "231": 1},
        "Student": {"0": 10, "31": 80, "331": 10},
        "BusinessPeople": {"0": 10, "31": 60, "331": 15, "21": 10, "231": 4, "2421": 1},
        "Pensioner": {"0": 10, "31": 85, "331": 5},
        "Tourist": {"0": 5, "31": 70, "331": 20, "3331": 5},
    },
}


def _complete_chain_row(values: dict[str, int]) -> dict[str, int]:
    return {name: int(values.get(name, 0)) for name in CHAIN_TEMPLATES}


CHAIN_RECOMMENDED_BP = {
    day: {group: _complete_chain_row({name: percent * 100 for name, percent in row.items()})
          for group, row in groups.items()}
    for day, groups in _CHAIN_RECOMMENDED_PERCENT.items()
}


def validate_chain_probabilities(probabilities: dict) -> dict[str, dict[str, dict[str, int]]]:
    """Validate and normalize the complete 24-row chain probability table."""
    if set(probabilities) != set(CHAIN_DAY_TYPES):
        raise ValueError("活动链概率必须包含四种日型")
    normalized = {}
    for day in CHAIN_DAY_TYPES:
        group_rows = probabilities.get(day)
        if not isinstance(group_rows, dict) or set(group_rows) != set(GROUPS):
            raise ValueError(f"{CHAIN_DAY_LABELS[day]}必须包含六类居民")
        normalized[day] = {}
        allowed = set(CHAIN_DAY_TEMPLATES[day])
        for group in GROUPS:
            row = group_rows[group]
            if not isinstance(row, dict) or not set(row).issubset(CHAIN_TEMPLATES):
                raise ValueError(f"{CHAIN_DAY_LABELS[day]} {GROUP_LABELS[group]}包含未知模板")
            complete = _complete_chain_row(row)
            if any(not isinstance(value, int) or not 0 <= value <= 10000 for value in complete.values()):
                raise ValueError("活动链概率必须是 0..10000 的整数基点")
            if any(complete[name] for name in set(CHAIN_TEMPLATES) - allowed):
                raise ValueError(f"{CHAIN_DAY_LABELS[day]}不能使用周五专用模板")
            if sum(complete.values()) != 10000:
                raise ValueError(f"{CHAIN_DAY_LABELS[day]} {GROUP_LABELS[group]}概率合计必须为 100.00%")
            normalized[day][group] = complete
    return normalized


def is_service_window(departures_minutes: list[int], current_minutes: int,
                      gap_minutes: int = TRANSIT_SERVICE_GAP_DEFAULT,
                      first_departure_buffer_minutes: int = TRANSIT_FIRST_DEPARTURE_BUFFER_DEFAULT) -> bool:
    """Reference implementation of the native service-window rule.

    ``departures_minutes`` is the merged total timetable for the current day.
    The native helper uses the same min/previous/next scan, so this function is
    also used by unit tests without requiring Unity or a live save.
    """
    if not departures_minutes:
        return False
    values = sorted({int(x) % (24 * 60) for x in departures_minutes})
    first, last = values[0], values[-1]
    now = int(current_minutes) % (24 * 60)
    if now < first - int(first_departure_buffer_minutes) or now >= last:
        return False
    previous = max((x for x in values if x <= now), default=None)
    following = min((x for x in values if x > now), default=None)
    return not (previous is not None and following is not None
                and following - previous > int(gap_minutes))


def select_chain_template_id(row: dict[str, int], roll: int, has_work: bool = True) -> int:
    """Reference selector used by validation tests and mirrored in injected IL."""
    if not 0 <= int(roll) < 10000:
        raise ValueError("活动链随机数必须在 0..9999")
    complete = _complete_chain_row(row)
    candidates = list(CHAIN_TEMPLATES)
    selection_roll = int(roll)
    if not has_work:
        candidates = candidates[:4]
        total = sum(complete[name] for name in candidates)
        if total == 0:
            return CHAIN_TEMPLATE_IDS["0"]
        selection_roll = selection_roll * total // 10000
    cumulative = 0
    for name in candidates:
        cumulative += complete[name]
        if selection_roll < cumulative:
            return CHAIN_TEMPLATE_IDS[name]
    return CHAIN_TEMPLATE_IDS["0"]


def pack_daily_plan(template_id: int, next_day: int) -> int:
    """Pack low-three-bit-first activities followed by [7, next weekday]."""
    if not 0 <= int(template_id) < len(CHAIN_TEMPLATES) or not 0 <= int(next_day) <= 6:
        raise ValueError("活动链模板或星期值无效")
    codes = tuple(CHAIN_TEMPLATES.values())[int(template_id)]
    packed = 0
    for index, code in enumerate(codes):
        packed |= code << (index * 3)
    packed |= 7 << (len(codes) * 3)
    packed |= int(next_day) << ((len(codes) + 1) * 3)
    return packed


def chain_row_metrics(row: dict[str, int]) -> tuple[Decimal, Decimal, Decimal]:
    complete = _complete_chain_row(row)
    work = sum(value for name, value in complete.items() if 2 in CHAIN_TEMPLATES[name])
    repeated = sum(value for name, value in complete.items()
                   if any(left == right == 3 for left, right in zip(
                       CHAIN_TEMPLATES[name], CHAIN_TEMPLATES[name][1:])))
    segments = sum(Decimal(value) * len(CHAIN_TEMPLATES[name]) for name, value in complete.items()) / Decimal(10000)
    return Decimal(work) / 100, Decimal(repeated) / 100, segments
WEIGHT_FIELDS = [
    ("TimeImportance", "时间权重", 0, 100),
    ("MoneyImportance", "金钱权重", 0, 100),
    ("QualityImportance", "质量权重", 0, 100),
    ("CarProbability", "私家车概率", 0, 100),
]

__all__ = ['EXPECTED_ASSEMBLY_SHA256',
 'GROUP_PENALTY_IL_OFFSETS',
 'NON_TRANSIT_GROUP_PENALTY_IL_OFFSETS',
 'TRANSIT_FIXED_OVERHEAD_IL_OFFSET',
 'PREPARE_HELPER_NAME',
 'CHAIN_SELECTOR_HELPER_NAME',
 'CHAIN_PACK_HELPER_NAME',
 'CHAIN_BUILDER_HELPER_NAME',
 'MAX_LINES_HELPER_NAME',
 'TRANSIT_SERVICE_HELPER_NAME',
 'TRANSIT_CANDIDATE_HELPER_NAME',
 'PLAN_PATCH_VERSION',
 'TRANSIT_TIME_MULTIPLIER_DEFAULT',
 'TRANSIT_SERVICE_GAP_DEFAULT',
 'TRANSIT_FIRST_DEPARTURE_BUFFER_DEFAULT',
 'ACTIVITY_PROBABILITY_DEFAULTS',
 'PLAN_DEFAULTS',
 'PLAN_SENTINEL_FLOOR',
 'DEFAULT_GAME_ROOT',
 'GROUPS',
 'GROUP_LABELS',
 'CHAIN_TEMPLATES',
 'CHAIN_TEMPLATE_NAMES',
 'CHAIN_TEMPLATE_IDS',
 'CHAIN_DAY_TYPES',
 'CHAIN_DAY_LABELS',
 'CHAIN_DAY_TEMPLATES',
 'CHAIN_RECOMMENDED_BP',
 'validate_chain_probabilities',
 'is_service_window',
 'select_chain_template_id',
 'pack_daily_plan',
 'chain_row_metrics',
 'WEIGHT_FIELDS',
 'PROJECT_ROOT',
 'RESOURCE_ROOT',
 'BACKUP_ROOT']
