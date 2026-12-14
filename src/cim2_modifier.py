"""Compatibility exports and lazy application entry point."""
from __future__ import annotations

import json
import os
import sys
from pathlib import Path
from model_settings import *
from model_settings import __all__ as _settings_exports
from assembly_editor import AssemblyEditor, patch_i32
from ruleset_editor import RulesetEditor, RULE_DEFAULTS, RULE_KEYS, RULE_PRESETS
from file_storage import backup, restore, sha256, _commit_assembly_pair
from cli_smoke import packaged_smoke_test

__all__ = [*_settings_exports, "AssemblyEditor", "RulesetEditor", "RULE_DEFAULTS", "RULE_KEYS",
           "RULE_PRESETS", "patch_i32", "sha256", "backup", "restore", "packaged_smoke_test"]

def main():
    if len(sys.argv)==3 and sys.argv[1] in ('--classic-test','--classic-repair-test'):
        from classic_smoke import test_classic
        path=Path(sys.argv[2]).resolve()
        if 'test_workspace' not in path.parts:
            raise SystemExit(2)
        try:
            from classic_repair_test import test_repair
            result=test_repair(path) if sys.argv[1]=='--classic-repair-test' else test_classic(path)
        except Exception:
            import traceback
            result=dict(ok=False,error=traceback.format_exc())
        with path.with_name('classic-result.json').open('x',encoding='utf-8') as stream:
            json.dump(result,stream,ensure_ascii=False)
        raise SystemExit(0 if result['ok'] else 1)
    if len(sys.argv) == 3 and sys.argv[1] == '--packaged-runtime-test':
        from cli_smoke import packaged_runtime_test
        target = Path(sys.argv[2])
        report = target.parent / 'packaged_runtime_result.json'
        try:
            result = packaged_runtime_test(target)
            code = 0
        except Exception as exc:
            result = {'ok': False, 'error': f'{type(exc).__name__}: {exc}'}
            code = 1
        report.write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding='utf-8')
        raise SystemExit(code)
    if len(sys.argv) == 3 and sys.argv[1] == "--packaged-smoke-test":
        smoke_target = Path(sys.argv[2])
        smoke_report = smoke_target.parent / "packaged_smoke_result.json"
        smoke_temp = smoke_report.with_name(smoke_report.name + ".tmp")
        try:
            smoke_result = packaged_smoke_test(smoke_target)
        except Exception as exc:
            smoke_result = {"ok": False, "error": f"{type(exc).__name__}: {exc}"}
            exit_code = 1
        else:
            exit_code = 0
        smoke_temp.write_text(json.dumps(smoke_result, ensure_ascii=False, indent=2),
                              encoding="utf-8")
        os.replace(smoke_temp, smoke_report)
        raise SystemExit(exit_code)
    from ui.app import run
    raise SystemExit(run(list(sys.argv)))


if __name__ == "__main__":
    main()
