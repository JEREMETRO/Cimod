"""Ruleset compatibility editor (outside the new UI)."""
from __future__ import annotations

import os
from pathlib import Path
from file_storage import backup

RULE_DEFAULTS = {
    "bus/vehicle-capacity": 150, "bus/vehicle-maintenance": 50,
    "bus/depot-speed": 150, "bus/depot-capacity": 250,
    "trolley/vehicle-capacity": 150, "trolley/vehicle-maintenance": 50,
    "trolley/depot-speed": 150, "trolley/depot-capacity": 250,
    "tram/vehicle-capacity": 240, "tram/vehicle-maintenance": 50,
    "tram/depot-speed": 150, "tram/depot-capacity": 250,
    "tram/stop-catchment": 140,
    "metro/vehicle-capacity": 500, "metro/vehicle-maintenance": 50,
    "metro/depot-speed": 150, "metro/depot-capacity": 250,
    "metro/stop-catchment": 250,
    "waterbus/vehicle-maintenance": 50, "waterbus/depot-speed": 150,
    "waterbus/depot-capacity": 250,
    "monorail/vehicle-maintenance": 50, "monorail/depot-speed": 150,
    "monorail/depot-capacity": 250,
    "general/time-speed": 7, "general/growth-player": 70,
    "general/car-amount": 50, "general/citizen-amount": 250,
}
RULE_KEYS = [
    "bus/vehicle-capacity", "bus/vehicle-maintenance", "bus/vehicle-quality",
    "bus/vehicle-energy", "bus/vehicle-acceleration", "bus/vehicle-cost",
    "bus/depot-speed", "bus/depot-capacity", "bus/depot-maintenance",
    "bus/depot-energy", "bus/depot-cost", "bus/stop-catchment",
    "bus/stop-maintenance", "bus/stop-quality", "bus/stop-energy", "bus/stop-cost",
    "trolley/vehicle-capacity", "trolley/vehicle-maintenance", "trolley/vehicle-quality",
    "trolley/vehicle-energy", "trolley/vehicle-acceleration", "trolley/vehicle-cost",
    "trolley/depot-speed", "trolley/depot-capacity", "trolley/depot-maintenance",
    "trolley/depot-energy", "trolley/depot-cost", "trolley/stop-catchment",
    "trolley/stop-maintenance", "trolley/stop-quality", "trolley/stop-energy", "trolley/stop-cost",
    "tram/vehicle-capacity", "tram/vehicle-maintenance", "tram/vehicle-quality",
    "tram/vehicle-energy", "tram/vehicle-acceleration", "tram/vehicle-cost",
    "tram/depot-speed", "tram/depot-capacity", "tram/depot-maintenance",
    "tram/depot-energy", "tram/depot-cost", "tram/stop-catchment",
    "tram/stop-maintenance", "tram/stop-quality", "tram/stop-energy", "tram/stop-cost",
    "metro/vehicle-capacity", "metro/vehicle-maintenance", "metro/vehicle-quality",
    "metro/vehicle-energy", "metro/vehicle-acceleration", "metro/vehicle-cost",
    "metro/depot-speed", "metro/depot-capacity", "metro/depot-maintenance",
    "metro/depot-energy", "metro/depot-cost", "metro/stop-catchment",
    "metro/stop-maintenance", "metro/stop-quality", "metro/stop-energy", "metro/stop-cost",
    "waterbus/vehicle-capacity", "waterbus/vehicle-maintenance", "waterbus/vehicle-quality",
    "waterbus/vehicle-energy", "waterbus/vehicle-acceleration", "waterbus/vehicle-cost",
    "waterbus/depot-speed", "waterbus/depot-capacity", "waterbus/depot-maintenance",
    "waterbus/depot-energy", "waterbus/depot-cost", "waterbus/stop-catchment",
    "waterbus/stop-maintenance", "waterbus/stop-quality", "waterbus/stop-energy", "waterbus/stop-cost",
    "monorail/vehicle-capacity", "monorail/vehicle-maintenance", "monorail/vehicle-quality",
    "monorail/vehicle-energy", "monorail/vehicle-acceleration", "monorail/vehicle-cost",
    "monorail/depot-speed", "monorail/depot-capacity", "monorail/depot-maintenance",
    "monorail/depot-energy", "monorail/depot-cost", "monorail/stop-catchment",
    "monorail/stop-maintenance", "monorail/stop-quality", "monorail/stop-energy", "monorail/stop-cost",
    "general/time-speed", "general/growth-player", "general/car-amount",
    "general/car-acceleration", "general/citizen-amount", "general/citizen-speed",
]
RULE_PRESETS = {
    "街机 Arcade": {"general/time-speed": 8, "general/growth-player": 80,
                    "tram/vehicle-capacity": 225, "tram/stop-catchment": 125,
                    "metro/vehicle-capacity": 500, "metro/stop-catchment": 250},
    "普通 Normal": {"general/time-speed": 7, "general/growth-player": 70,
                    "tram/vehicle-capacity": 240, "tram/stop-catchment": 140},
    "专家 Expert": {"general/time-speed": 6, "general/growth-player": 60,
                    "tram/vehicle-capacity": 225, "tram/stop-catchment": 125,
                    "metro/vehicle-capacity": 500, "metro/stop-catchment": 250},
}


class RulesetEditor:
    def __init__(self, path: Path):
        self.path = path

    def read_values(self) -> dict[str, int]:
        # Ruleset files use CIM2 DataSerializer (big-endian UTF-16 strings).
        # Values are extracted conservatively from the explicit key/value
        # records; unknown records are left untouched.
        return {key: value for key, value, _ in self._records()}

    def _records(self):
        raw = self.path.read_bytes(); p = 5
        if raw[p] != 254: raise ValueError("不是 CIM2 RulesetData 文件")
        p += 2  # object marker + unique shared-type marker
        n = (raw[p] << 16) | (raw[p + 1] << 8) | raw[p + 2]; p += 3 + n * 2
        p += 8  # saveTime
        def unique(pos):
            first = raw[pos]; length = (first << 16) | (raw[pos + 1] << 8) | raw[pos + 2]
            start = pos + 3; return raw[start:start + length * 2].decode("utf-16-be"), start + length * 2
        _, p = unique(p)
        count_pos = p; count = int.from_bytes(raw[p:p + 2], "big"); p += 2
        shared = []
        def shared_string(pos):
            marker = raw[pos]; pos += 1
            if marker == 254:
                value, pos = unique(pos); shared.append(value); return value, pos
            if marker == 255: return None, pos
            index = (marker << 8) | raw[pos]; return shared[index], pos + 1
        records = []
        for _ in range(count):
            category, p = shared_string(p); ident, p = shared_string(p)
            value_pos = p; value = int.from_bytes(raw[p:p + 2], "big", signed=True); p += 2
            records.append((f"{category}/{ident}", value, value_pos))
        return records

    def write_values(self, values: dict[str, int]) -> None:
        raw = bytearray(self.path.read_bytes()); records = self._records()
        found = set()
        for key, _, pos in records:
            if key in values:
                value = int(values[key])
                if not -32768 <= value <= 32767: raise ValueError(f"{key} 超出 Int16 范围")
                raw[pos:pos + 2] = value.to_bytes(2, "big", signed=True); found.add(key)
        # Add missing records before the existing zero padding.  Unique
        # shared strings are legal and avoid changing the shared-string table.
        missing = [(k, int(v)) for k, v in values.items() if k not in found]
        if missing:
            end = max((pos + 2 for _, _, pos in records), default=0)
            payload = bytearray()
            for key, value in missing:
                category, ident = key.split("/", 1)
                for text in (category, ident):
                    encoded = text.encode("utf-16-be"); payload += bytes([254, 0, len(text) >> 8, len(text) & 255]) + encoded
                payload += value.to_bytes(2, "big", signed=True)
            raw[end:end] = payload
            count_pos = self._count_pos()
            raw[count_pos:count_pos + 2] = (len(records) + len(missing)).to_bytes(2, "big")
        backup(self.path)
        temp = self.path.with_name(self.path.name + ".cim2mod.tmp")
        temp.write_bytes(raw)
        os.replace(temp, self.path)

    def _count_pos(self):
        raw=self.path.read_bytes(); p=5; p += 2; n=(raw[p]<<16)|(raw[p+1]<<8)|raw[p+2]; p += 3+n*2+8
        first=raw[p]; n=(first<<16)|(raw[p+1]<<8)|raw[p+2]; return p+3+n*2



__all__ = ["RulesetEditor", "RULE_DEFAULTS", "RULE_KEYS", "RULE_PRESETS"]
