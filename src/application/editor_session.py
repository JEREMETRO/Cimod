"""File-independent draft state. Accept only successful, re-read service snapshots."""
from __future__ import annotations

from copy import deepcopy
from application.settings_schema import (
    EditorSnapshot, FIELDS, JSONValue, SaveScope, format_value, in_scope,
    is_daily_key, parameter_held, parse_value, validate_draft,
)


class EditorSession:
    def __init__(self, snapshot: EditorSnapshot):
        self._snapshot = deepcopy(snapshot)
        self._raw: dict[str, str | bool] = {}
        self._daily_included = False

    @property
    def snapshot(self) -> EditorSnapshot:
        return deepcopy(self._snapshot)

    @property
    def daily_included(self) -> bool:
        return self._daily_included

    @property
    def raw_values(self) -> dict[str, str | bool]:
        return dict(self._raw)

    def raw_value(self, key: str) -> str | bool:
        return self._raw.get(key, format_value(key, self._snapshot.values.get(key)))

    def current_value(self, key: str) -> JSONValue:
        if key in self._raw:
            return parse_value(key, self._raw[key])
        return deepcopy(self._snapshot.values.get(key))

    def set_value(self, key: str, raw: str | bool) -> None:
        if key not in FIELDS:
            raise KeyError(key)
        if type(raw) not in (str, bool):
            raise TypeError('Draft input must be text or boolean')
        self._raw[key] = raw

    def set_daily_included(self, included: bool) -> None:
        self._daily_included = bool(included)

    def discard_daily_draft(self) -> None:
        self._raw = {key: value for key, value in self._raw.items() if not is_daily_key(key)}

    def _dirty_keys(self) -> frozenset[str]:
        dirty = set()
        for key, raw in self._raw.items():
            try:
                value = parse_value(key, raw)
            except ValueError:
                if raw != format_value(key, self._snapshot.values.get(key)):
                    dirty.add(key)
            else:
                if key not in self._snapshot.values or value != self._snapshot.values[key]:
                    dirty.add(key)
        return frozenset(dirty)

    @property
    def active_dirty_keys(self) -> frozenset[str]:
        return frozenset(key for key in self._dirty_keys() if not self._held(key))

    @property
    def held_dirty_keys(self) -> frozenset[str]:
        return frozenset(key for key in self._dirty_keys() if self._held(key))

    def _held(self, key: str) -> bool:
        if is_daily_key(key) and not self._daily_included:
            return True
        return parameter_held(key, self._snapshot.values, self._raw)

    def validate(self, scope: SaveScope):
        return validate_draft(self._snapshot, self._raw, self._daily_included, scope)

    def accept_saved(self, snapshot: EditorSnapshot, scope: SaveScope) -> None:
        if snapshot.identity.path != self._snapshot.identity.path:
            raise ValueError('Saved snapshot belongs to another file')
        self._snapshot = deepcopy(snapshot)
        for key, raw in list(self._raw.items()):
            if not in_scope(key, scope, self._daily_included) or self._held(key):
                continue
            try:
                value = parse_value(key, raw)
            except ValueError:
                continue
            if key in snapshot.values and value == snapshot.values[key]:
                del self._raw[key]
