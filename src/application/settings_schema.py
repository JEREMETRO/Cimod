"""Pure, scoped draft validation. All persisted probability values are basis points."""
from __future__ import annotations

from copy import deepcopy
from dataclasses import dataclass
from decimal import Decimal
from enum import StrEnum
from pathlib import Path
import re
from typing import TypeAlias

JSONValue: TypeAlias = None | bool | int | float | str | list['JSONValue'] | dict[str, 'JSONValue']

GROUP_LABELS = {
    'BlueCollar': '蓝领', 'WhiteCollar': '白领', 'Student': '学生',
    'BusinessPeople': '商务人士', 'Pensioner': '退休人员', 'Tourist': '游客',
}
DAY_LABELS = {'mon_thu': '周一至周四', 'friday': '周五', 'saturday': '周六', 'sunday': '周日'}
WEIGHT_LABELS = {'TimeImportance': '时间偏好', 'MoneyImportance': '费用偏好',
                 'QualityImportance': '质量偏好', 'CarProbability': '开车倾向'}
TEMPLATE_LABELS = {
    '0': '当天不安排活动', '31': '休闲 → 回家', '331': '休闲 → 休闲 → 回家',
    '3331': '休闲 → 休闲 → 休闲 → 回家', '21': '工作或上学 → 回家',
    '231': '工作或上学 → 休闲 → 回家', '2421': '工作或上学 → 第二类活动 → 返回工作 → 回家',
    '24231': '工作或上学 → 第二类活动 → 返回工作 → 休闲 → 回家',
    '2331': '工作或上学 → 休闲 → 休闲 → 回家',
    '242331': '工作或上学 → 第二类活动 → 返回工作 → 休闲 → 休闲 → 回家',
}


@dataclass(frozen=True)
class FileIdentity:
    path: Path
    dll_sha256: str
    sidecar_sha256: str | None
    runtime_sha256: str | None = None

    def __post_init__(self):
        object.__setattr__(self, 'path', Path(self.path))


@dataclass(frozen=True)
class EditorSnapshot:
    identity: FileIdentity
    values: dict[str, JSONValue]
    metadata: dict[str, JSONValue]
    compatibility: str

    def __post_init__(self):
        object.__setattr__(self, 'values', deepcopy(self.values))
        object.__setattr__(self, 'metadata', deepcopy(self.metadata))


class SaveScope(StrEnum):
    ALL_CHANGES = 'all_changes'
    UI_FIX = 'ui_fix'
    MAP_FIX = 'map_fix'
    STAGE_FIX = 'stage_fix'
    BUS_TIMETABLE_FIX = 'bus_timetable_fix'
    MULTIPLAYER_FIX = 'multiplayer_fix'
    SIMULATION_FIX = 'simulation_fix'


@dataclass(frozen=True)
class ValidationIssue:
    key: str
    message: str


@dataclass(frozen=True)
class ValidatedChanges:
    values: dict[str, JSONValue]
    dirty_keys: frozenset[str]
    include_daily_plan: bool

    def __post_init__(self):
        object.__setattr__(self, 'values', deepcopy(self.values))
        object.__setattr__(self, 'dirty_keys', frozenset(self.dirty_keys))


@dataclass(frozen=True)
class FieldSpec:
    key: str
    label: str
    kind: str = 'integer'
    minimum: int = 0
    maximum: int = 100
    choices: tuple[str, ...] = ()
    help_text: str = ''


FIELDS: dict[str, FieldSpec] = {}
PARAMETER_SWITCHES = {
    'simulation.x64_enabled': 'simulation.enabled',
    'transit.actual_walk': 'fixes.stage_transit',
    'transit.max_lines': 'transit.max_lines_enabled',
    'autosave.interval_minutes': 'autosave.quicksave_enabled',
    'autosave.auto_city': 'autosave.daily_enabled',
    'autosave.city_name': 'autosave.daily_enabled',
    'autosave.daily_directory': 'autosave.daily_enabled',
}
for field, label in WEIGHT_LABELS.items():
    for group, group_label in GROUP_LABELS.items():
        key = f'weights.{field}.{group}'
        FIELDS[key] = FieldSpec(key, f'{group_label} · {label}')
for key, label, lo, hi in (
    ('max_lines', '最多乘坐线路数', 1, 100), ('group_penalty', '换乘代价', 0, 10000000),
    ('time_multiplier', '公交耗时比较系数', 0, 1000),
    ('service_gap_minutes', '停运间隔阈值', 1, 1440),
    ('first_buffer_minutes', '首班等待上限', 0, 1440), ('search_strength', '搜索强度', 1, 4096),
    ('candidate_percent', '随机候选范围（%）', 0, 100),
):
    path = f'transit.{key}'
    FIELDS[path] = FieldSpec(path, label, minimum=lo, maximum=hi)
for key, label in (('transit.max_lines_enabled', '限制乘坐线路数'),
                   ('simulation.enabled', '模拟进程优化'),
                   ('simulation.x64_enabled', '64位运行'),
                   ('transit.service_enabled', '按运营时间选择公交'),
                   ('fixes.stage_transit', '算路算法优化'),
                   ('transit.actual_walk', '使用实际步行距离'),
                   ('fixes.bus_timetable', '启用可自定义间隔、支持上下行的时刻表'),
                   ('fixes.multiplayer_sync', '多人线路同步修复'),
                   ('fixes.object_display', '对象显示修复'),
                   ('fixes.pov_camera', '第一人称视角'),
                   ('hidpi.enabled', '高分屏适配'),
                   ('fixes.ui_mesh_capacity', '界面绘制修复'), ('fixes.map_recovery', '地图修复')):
    FIELDS[key] = FieldSpec(key, label, kind='boolean')
for key, label in (
    ('morning_minutes', '上班与上学'), ('leisure_minutes', '休闲活动'),
    ('evening_minutes', '工作日下班'), ('new_citizen_cutoff_minutes', '新居民当日活动截止'),
    ('pregen_end_minutes', '夜间计划生成结束'),
):
    path = f'daily.{key}'
    FIELDS[path] = FieldSpec(path, label, kind='clock', maximum=1439)
for key, label in (
    ('morning_dispersion_minutes', '上班与上学分散程度'),
    ('leisure_dispersion_minutes', '休闲分散程度'), ('evening_dispersion_minutes', '下班分散程度'),
):
    path = f'daily.{key}'
    FIELDS[path] = FieldSpec(path, label, minimum=1, maximum=1000)
for key, label in (
    ('weekday_work', '工作日工作与上学倾向'), ('weekend_work', '周末工作与上学倾向'),
    ('leisure_branch_1', '休闲前追加工作倾向'), ('leisure_branch_2', '首轮活动后回家倾向'),
    ('leisure_branch_3', '后续活动后回家倾向'), ('second_leisure_roll', '休闲地点选择范围'),
):
    path = f'daily.{key}'
    FIELDS[path] = FieldSpec(path, label, maximum=10,
                           help_text='效果范围待验证；保留文件中的原值。' if key == 'second_leisure_roll' else '')
FIELDS['daily.chain_mode'] = FieldSpec('daily.chain_mode', '活动生成方式', kind='choice',
                                     choices=('original', 'template'))
for key, title in (('quicksave_enabled', '定时快速保存'), ('daily_enabled', '每日存档')):
    path = 'autosave.' + key
    FIELDS[path] = FieldSpec(path, title, kind='boolean')
FIELDS['autosave.auto_city'] = FieldSpec('autosave.auto_city', '自动提取', kind='boolean')
FIELDS['autosave.interval_minutes'] = FieldSpec('autosave.interval_minutes', '保存间隔（现实分钟）', minimum=1, maximum=1440)
FIELDS['autosave.city_name'] = FieldSpec('autosave.city_name', '城市名', kind='city_name')
FIELDS['autosave.daily_directory'] = FieldSpec('autosave.daily_directory', '存档文件夹', kind='directory')
for day, day_label in DAY_LABELS.items():
    for group, group_label in GROUP_LABELS.items():
        for template, label in TEMPLATE_LABELS.items():
            path = f'chains.{day}.{group}.{template}'
            FIELDS[path] = FieldSpec(path, f'{day_label} · {group_label} · {label}', kind='percent', maximum=10000)


def is_daily_key(key: str) -> bool:
    return key.startswith(('daily.', 'chains.'))


def parameter_held(key: str, values: dict, raw: dict) -> bool:
    if key == 'transit.candidate_percent':
        return not all(raw.get(switch,values.get(switch,False)) is True
                       for switch in ('fixes.stage_transit','transit.service_enabled'))
    if key == 'autosave.city_name' and raw.get('autosave.auto_city', values.get('autosave.auto_city', False)) is True:
        return True
    switch = PARAMETER_SWITCHES.get(key)
    return switch is not None and raw.get(switch, values.get(switch, False)) is not True


def in_scope(key: str, scope: SaveScope, include_daily_plan: bool) -> bool:
    scope = SaveScope(scope)
    if scope == SaveScope.UI_FIX:
        return key == 'fixes.ui_mesh_capacity'
    if scope == SaveScope.MAP_FIX:
        return key == 'fixes.map_recovery'
    if scope == SaveScope.STAGE_FIX:
        return key in ('fixes.stage_transit', 'transit.actual_walk')
    if scope == SaveScope.BUS_TIMETABLE_FIX:
        return key == 'fixes.bus_timetable'
    if scope == SaveScope.MULTIPLAYER_FIX:
        return key == 'fixes.multiplayer_sync'
    if scope == SaveScope.SIMULATION_FIX:
        return key.startswith('simulation.')
    return not is_daily_key(key) or include_daily_plan


def parse_value(key: str, raw: str | bool) -> JSONValue:
    spec = FIELDS[key]
    if spec.kind == 'boolean':
        if type(raw) is not bool:
            raise ValueError('请选择启用或关闭。')
        return raw
    if not isinstance(raw, str):
        raise ValueError('请输入有效数值。')
    text = raw.strip()
    if spec.kind in ('city_name', 'directory'):
        from autosave_editor import DEFAULT_SETTINGS, normalize_settings
        field = key.split('.', 1)[1]
        try:
            return normalize_settings(DEFAULT_SETTINGS, **{field: raw})[field]
        except (ValueError, TypeError) as exc:
            raise ValueError('请检查标出的设置。') from exc
    if spec.kind == 'choice':
        if text not in spec.choices:
            raise ValueError('请选择有效的活动生成方式。')
        return text
    if spec.kind == 'clock':
        if not re.fullmatch(r'[0-2][0-9]:[0-5][0-9]', text):
            raise ValueError('请使用00:00～23:59的时间，例如07:30。')
        hour, minute = map(int, text.split(':'))
        value = hour * 60 + minute
        if hour > 23:
            raise ValueError('请使用00:00～23:59的时间，例如07:30。')
        return value
    if spec.kind == 'percent':
        if not re.fullmatch(r'[0-9]+(?:\.[0-9]{1,2})?', text):
            raise ValueError('请输入0～100的百分比，最多两位小数。')
        value = int(Decimal(text) * 100)
        if not 0 <= value <= 10000:
            raise ValueError('请输入0～100的百分比，最多两位小数。')
        day, _, template = key.split('.')[1:]
        if day != 'friday' and template in ('2331', '242331') and value:
            raise ValueError('此活动组合仅可用于周五。')
        return value
    if not re.fullmatch(r'[+-]?[0-9]+', text):
        raise ValueError(f'请输入{spec.minimum}～{spec.maximum}的整数。')
    value = int(text)
    if not spec.minimum <= value <= spec.maximum:
        raise ValueError(f'请输入{spec.minimum}～{spec.maximum}的整数。')
    return value


def format_value(key: str, value: JSONValue) -> str | bool:
    spec = FIELDS[key]
    if spec.kind == 'boolean':
        return value if type(value) is bool else False
    if value is None:
        return ''
    if spec.kind == 'clock':
        minutes = int(value)
        return f'{minutes // 60:02d}:{minutes % 60:02d}'
    if spec.kind == 'percent':
        return f'{Decimal(int(value)) / 100:.2f}'
    return str(value)


def validate_draft(snapshot: EditorSnapshot, raw: dict[str, str | bool],
                   include_daily_plan: bool, scope: SaveScope) -> ValidatedChanges | tuple[ValidationIssue, ...]:
    scope = SaveScope(scope)
    values = deepcopy(snapshot.values)
    dirty: set[str] = set()
    issues: list[ValidationIssue] = []
    for key, text in raw.items():
        if not in_scope(key, scope, include_daily_plan):
            continue
        if parameter_held(key, values, raw):
            continue
        if key not in FIELDS:
            issues.append(ValidationIssue(key, '此设置不能编辑。'))
            continue
        try:
            value = parse_value(key, text)
        except ValueError as exc:
            # Unchanged legacy representations are retained; user changes are validated.
            if key in snapshot.values and text == format_value(key, snapshot.values[key]):
                continue
            issues.append(ValidationIssue(key, str(exc)))
            continue
        if value == snapshot.values.get(key) and key in snapshot.values:
            continue
        if (key.startswith('fixes.') or key == 'hidpi.enabled') and type(snapshot.values.get(key)) is not bool:
            issues.append(ValidationIssue(key, '无法确认此修复状态，请重新读取游戏文件。'))
            continue
        values[key] = value
        dirty.add(key)
    if ('fixes.stage_transit' in dirty and not values['fixes.stage_transit']
            and snapshot.values.get('transit.actual_walk')):
        values['transit.actual_walk'] = False
        dirty.add('transit.actual_walk')
    daily_dirty = any(is_daily_key(key) for key in dirty)
    if (scope != SaveScope.BUS_TIMETABLE_FIX and values.get('autosave.daily_enabled') is True
            and values.get('autosave.auto_city', True) is False
            and not values.get('autosave.city_name')
            and not any(issue.key == 'autosave.city_name' for issue in issues)):
        issues.append(ValidationIssue('autosave.city_name', '请检查标出的设置。'))
    dependent_keys = set()
    if 'transit.max_lines_enabled' in dirty and values.get('transit.max_lines_enabled'):
        dependent_keys.add('transit.max_lines')
    if 'transit.service_enabled' in dirty and values.get('transit.service_enabled'):
        dependent_keys.update(('transit.service_gap_minutes', 'transit.first_buffer_minutes',
                               'transit.search_strength'))
    if (dirty & {'transit.service_enabled','fixes.stage_transit'} and
            values.get('transit.service_enabled') and values.get('fixes.stage_transit')):
        dependent_keys.add('transit.candidate_percent')
    if daily_dirty:
        dependent_keys.update(key for key in values if key.startswith('daily.') and key in FIELDS)
        end = values.get('daily.pregen_end_minutes')
        cutoff = values.get('daily.new_citizen_cutoff_minutes')
        if isinstance(end, int) and isinstance(cutoff, int) and end > cutoff:
            issues.append(ValidationIssue('daily.pregen_end_minutes',
                          '夜间计划生成结束时间不能晚于新居民当日活动截止时间。'))
    for key in sorted(dependent_keys):
        if key not in values or any(issue.key == key for issue in issues):
            continue
        try:
            parse_value(key, format_value(key, values[key]))
        except (ValueError, TypeError) as exc:
            issues.append(ValidationIssue(key, str(exc)))
    rows = {tuple(key.split('.')[1:3]) for key in dirty if key.startswith('chains.')}
    if daily_dirty and values.get('daily.chain_mode') == 'template':
        rows.update(tuple(key.split('.')[1:3]) for key in values if key.startswith('chains.') and key in FIELDS)
    for day, group in sorted(rows):
        prefix = f'chains.{day}.{group}.'
        row = {key: value for key, value in values.items() if key.startswith(prefix) and key in FIELDS}
        first = next((key for key in raw if key in dirty and key.startswith(prefix)), prefix + '0')
        if day != 'friday' and any(row.get(prefix + template, 0) for template in ('2331', '242331')):
            issues.append(ValidationIssue(first, '此活动组合仅可用于周五。'))
        if any(type(value) is not int or not 0 <= value <= 10000 for value in row.values()):
            issues.append(ValidationIssue(first, '活动组合包含无效概率，请检查此组设置。'))
        else:
            total = sum(row.values())
            if total != 10000:
                issues.append(ValidationIssue(first,
                    f'{DAY_LABELS[day]} · {GROUP_LABELS[group]}的概率合计为{Decimal(total) / 100:.2f}%，请调整为100.00%。'))
    if issues:
        return tuple(issues)
    if (scope == SaveScope.ALL_CHANGES and snapshot.values.get('autosave.requires_upgrade') is True
            and type(values.get('autosave.daily_enabled')) is bool):
        dirty.add('autosave.daily_enabled')
    if (scope == SaveScope.ALL_CHANGES and snapshot.values.get('hidpi.requires_upgrade') is True
            and type(values.get('hidpi.enabled')) is bool):
        dirty.add('hidpi.enabled')
    if scope == SaveScope.ALL_CHANGES:
        for repair in ('map_recovery', 'multiplayer_sync', 'object_display'):
            key = 'fixes.' + repair
            if snapshot.values.get(key + '_requires_upgrade') is True and type(values.get(key)) is bool:
                dirty.add(key)
    if (scope in (SaveScope.ALL_CHANGES, SaveScope.STAGE_FIX)
            and snapshot.values.get('fixes.stage_transit_requires_upgrade') is True
            and type(values.get('fixes.stage_transit')) is bool):
        dirty.add('fixes.stage_transit')
    if (scope in (SaveScope.ALL_CHANGES, SaveScope.BUS_TIMETABLE_FIX)
            and snapshot.values.get('fixes.bus_timetable_requires_upgrade') is True
            and type(values.get('fixes.bus_timetable')) is bool):
        dirty.add('fixes.bus_timetable')
    if (scope in (SaveScope.ALL_CHANGES, SaveScope.SIMULATION_FIX)
            and snapshot.values.get('simulation.requires_upgrade') is True
            and type(values.get('simulation.enabled')) is bool):
        dirty.add('simulation.enabled')
    return ValidatedChanges(values, frozenset(dirty), bool(include_daily_plan and daily_dirty))
