"""Shared actual-DLL fixtures and preservation checks for autosave conflicts."""
from pathlib import Path
import gc
import shutil

import cim2_modifier as mod
import clr

ROOT = Path(__file__).resolve().parents[1]
clr.AddReference(str(ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition
from stage_transit_patch import fingerprint, walk


def autosave_bodies(path):
    assembly = AssemblyDefinition.ReadAssembly(str(path))
    try:
        bodies = {str(method.FullName): fingerprint(method)
                  for owner in walk(assembly.MainModule.Types)
                  if 'autosave' in str(owner.Name).lower()
                  for method in owner.Methods if method.HasBody}
        assert bodies, 'autosave runtime was lost'
        return bodies
    finally:
        assembly.Dispose()


def release(editor):
    if editor.pe is not None:
        editor.pe.close()
    editor.pe = None
    gc.collect()


def edit(path, method, *args, **kwargs):
    editor = mod.AssemblyEditor(path)
    try:
        return getattr(editor, method)(*args, **kwargs)
    finally:
        release(editor)


def verify(path, settings, penalty, bodies=None, map_enabled=None, fixes=None):
    editor = mod.AssemblyEditor(path)
    try:
        assert editor.autosave_settings() == settings
        assert editor.group_penalty() == penalty, 'autosave changed native group penalty'
        if map_enabled is not None:
            assert editor.map_recovery_settings() == map_enabled
        if fixes is not None:
            assert editor.game_fix_settings() == fixes
        assert editor.sidecar_meta['private_probe'] == {'nested': ['keep', 9]}
        assert editor.sidecar_meta['autosave']['future_option'] == {'keep': True}
    finally:
        release(editor)
    if bodies is not None:
        assert autosave_bodies(path) == bodies, 'unrelated save rewrote autosave implementation'


def fixture(out, quick, daily):
    path = out / ('quick-%s-daily-%s.dll' % (quick, daily))
    shutil.copy2(ROOT / 'data/test_Assembly-CSharp.dll', path)
    editor = mod.AssemblyEditor(path)
    try:
        penalty = editor.group_penalty()
        editor.sidecar_meta = {'private_probe': {'nested': ['keep', 9]},
                               'autosave': {'future_option': {'keep': True}}}
        settings = dict(quicksave_enabled=quick, daily_enabled=daily, interval_minutes=19,
                        city_name='秋山市, 新区', daily_directory=r'D:\中文 存档')
        editor.patch_autosave(**settings)
    finally:
        release(editor)
    baseline = autosave_bodies(path)
    verify(path, settings, penalty, baseline)
    return path, settings, penalty, baseline
