"""Transit settings; service-dependent controls follow explicit enable switches."""
from PySide6.QtWidgets import QFrame
from ui import copy
from ui.controls import CollapsibleSection, PageBase, form_layout, label


class TransitPage(PageBase):
    def __init__(self, session=None, parent=None):
        super().__init__('公交出行', session=session, parent=parent)
        self._busy = False
        common = QFrame(self.body)
        common.setObjectName('card')
        form = form_layout(common)
        self.add_field('transit.max_lines_enabled', form)
        self.add_field('transit.max_lines', form, '1条为直达，2条最多换乘一次。')
        self.add_field('fixes.stage_transit', form)
        self.add_field('transit.actual_walk', form, indent=24)
        self.add_field('transit.service_enabled', form, '按预计到站时间检查可用班次。')
        self.add_field('fixes.bus_timetable', form, copy.BUS_TIMETABLE_FIX['description'])
        self.body_layout.addWidget(common)
        self.advanced = CollapsibleSection(parent=self.body)
        self.advanced.toggle.setObjectName('transitAdvanced')
        advanced = form_layout(self.advanced.content)
        self.add_field('transit.service_gap_minutes', advanced, '超过此发车间隔，划分为不同运营时段。单位：分钟。')
        self.add_field('transit.first_buffer_minutes', advanced, '允许提前到站等候首班或复班的时间。单位：分钟。')
        self.add_field('transit.search_strength', advanced)
        self.add_field('transit.candidate_percent', advanced,
                       '候选路线相对最优耗时、综合代价的偏差上限。\n'
                       '默认10%；0%仅在并列最优方案中随机选择。')
        self.add_field('transit.group_penalty', advanced)
        self.add_field('transit.time_multiplier', advanced)
        self.defaults_button = self.make_defaults_button('transit', self.advanced.content)
        advanced.addRow(self.defaults_button)
        self.body_layout.addWidget(self.advanced)
        self.body_layout.addStretch()
        self.load_session(session)

    def set_operation_busy(self, busy: bool) -> None:
        self._busy = busy
        self.update_dependencies()

    def update_dependencies(self) -> None:
        if 'transit.search_strength' not in self.editors:
            return
        valid = self.session is not None
        limit = valid and self.editors['transit.max_lines_enabled'].isChecked()
        service = valid and self.editors['transit.service_enabled'].isChecked()
        self.editors['transit.candidate_percent'].setEnabled(
            service and self.editors['fixes.stage_transit'].isChecked())
        self.editors['transit.max_lines'].setEnabled(limit)
        for key in ('transit.service_gap_minutes', 'transit.first_buffer_minutes', 'transit.search_strength'):
            self.editors[key].setEnabled(service)

        snapshot = self.session.snapshot if valid else None
        value = snapshot.values.get('fixes.stage_transit') if snapshot else None
        known = type(value) is bool
        stage = self.editors['fixes.stage_transit']
        stage.setEnabled(known and not self._editing_locked)
        self.editors['transit.actual_walk'].setEnabled(stage.isEnabled() and stage.isChecked())
        timetable = self.editors['fixes.bus_timetable']
        available = snapshot is not None and type(snapshot.values.get('fixes.bus_timetable')) is bool
        timetable.setEnabled(available and not self._editing_locked)
        timetable.setToolTip(copy.BUS_TIMETABLE_FIX['description'] if available else copy.UNKNOWN_FIX)
        needs_upgrade = known and snapshot.values.get('fixes.stage_transit_requires_upgrade') is True
        stage.setToolTip(copy.UNKNOWN_FIX if not known else
                         copy.STAGE_FIX['upgrade'] if needs_upgrade and stage.isChecked() else '')
