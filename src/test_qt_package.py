"""Static product package contracts; never import Qt/CLR or run a build.

Analysis and EXE are captured at the PyInstaller boundary. The synthetic TOC
exercises post-analysis filtering, not the actual dependency graph. PowerShell
checks below are source contracts only; real script/EXE acceptance is deferred.
"""
from __future__ import annotations

from pathlib import Path
import re
import sys
from types import ModuleType, SimpleNamespace
import unittest
from unittest.mock import patch
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
BRANDING = ROOT / 'src/ui/assets/branding'


def capture_recipe(binaries=(), datas=()):
    captures = {}
    hooks = ModuleType('PyInstaller.utils.hooks')
    hooks.collect_submodules = lambda name: [name + '.synthetic_child']
    def analysis(scripts, **kwargs):
        captures['analysis'] = (scripts, kwargs)
        return SimpleNamespace(scripts=[('entry', scripts[0], 'PYSOURCE')],
                               pure=[], binaries=list(binaries), datas=list(datas))
    def exe(*args, **kwargs):
        captures['exe'] = (args, kwargs)
    namespace = {'SPECPATH': str(ROOT), 'Analysis': analysis,
                 'PYZ': lambda pure: ('PYZ', pure), 'EXE': exe}
    with patch.dict(sys.modules, {'PyInstaller.utils.hooks': hooks}):
        exec(compile((ROOT / 'CIM2_Modifier.spec').read_text(encoding='utf-8'),
                     'CIM2_Modifier.spec', 'exec'), namespace)
    return captures


class QtProductPackageTests(unittest.TestCase):
    def test_exact_brand_resources_resolve_at_runtime_path(self):
        # A wrong destination or directory glob silently breaks icons/ships QA PNGs.
        capture = capture_recipe()
        scripts, analysis = capture['analysis']
        self.assertEqual(scripts, [str(ROOT / 'Cimod.py')])
        expected = {
            (str(BRANDING / name), 'src/ui/assets/branding')
            for name in ('modifier-symbol.svg', 'modifier-symbol-16.svg',
                         'modifier-symbol-20.svg', 'modifier-symbol-24.svg', 'modifier.ico',
                         'checkmark.svg', 'dropdown-chevron.svg')
        }
        expected.update({(str(ROOT / 'VERSION'), '.'),
                         (str(ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'),
                          'data/Mono.Cecil/lib/net40')})
        from runtime64_contract import MANIFEST_SHA256
        if MANIFEST_SHA256 is not None:
            expected.add((str(ROOT / 'data/runtime64'), 'data/runtime64'))
        self.assertEqual(set(analysis['datas']), expected)
        self.assertEqual(len(analysis['datas']), 9 + int(MANIFEST_SHA256 is not None))
        for source, _ in analysis['datas']:
            if Path(source) == ROOT / 'data/runtime64':
                self.assertTrue(Path(source).is_dir(), source)
            else:
                self.assertTrue(Path(source).is_file(), source)

    def test_product_exe_has_brand_icon_and_per_monitor_v2_manifest(self):
        _, options = capture_recipe()['exe']
        self.assertEqual(options.get('icon'), str(BRANDING / 'modifier.ico'))
        self.assertEqual(options['name'], 'Cimod')
        self.assertFalse(options['console'])
        self.assertFalse(options['upx'])
        manifest = ET.fromstring(options.get('manifest', '<missing/>'))
        awareness = manifest.find('.//{http://schemas.microsoft.com/SMI/2016/WindowsSettings}dpiAwareness')
        self.assertIsNotNone(awareness)
        self.assertEqual(awareness.text, 'PerMonitorV2')

    def test_only_product_plugins_survive_without_dropping_backend_dependencies(self):
        # Fixture includes all actual product consumers plus unrelated hook extras.
        names = [
            'PySide6/plugins/platforms/qwindows.dll',
            'PySide6/plugins/styles/qmodernwindowsstyle.dll',
            'PySide6/plugins/imageformats/qsvg.dll',
            'PySide6/plugins/iconengines/qsvgicon.dll',
            'PySide6/plugins/imageformats/qico.dll',
            'PySide6/plugins/platforms/qoffscreen.dll',
            'PySide6/plugins/generic/qtuiotouchplugin.dll',
            'PySide6/plugins/imageformats/qjpeg.dll',
            'PySide6/Qt6Network.dll', 'PySide6/opengl32sw.dll',
            'PySide6/Qt6Core.dll', 'PySide6/Qt6Gui.dll',
            'PySide6/Qt6Widgets.dll', 'PySide6/Qt6Svg.dll',
            'PySide6/QtCore.pyd', 'PySide6/QtGui.pyd',
            'PySide6/QtWidgets.pyd', 'PySide6/QtSvg.pyd',
            'python312.dll', 'pythonnet/runtime/Python.Runtime.dll',
        ]
        rows = [(name, 'C:/env/' + name, 'BINARY') for name in names]
        actual = capture_recipe(rows)['exe'][0][2]
        expected = names[:5] + names[10:]
        self.assertEqual([row[0] for row in actual], expected)

    def test_filter_handles_windows_case_and_foreign_poppler_icu(self):
        rows = [
            ('PySide6\\plugins\\imageformats\\qico.dll', 'C:/env/qico.dll', 'BINARY'),
            ('PYSIDE6\\QT6NETWORK.DLL', 'C:/env/Qt6Network.dll', 'BINARY'),
            ('icuuc.dll', 'C:\\Tools\\Poppler\\bin\\icuuc.dll', 'BINARY'),
            ('icuin.dll', 'C:/Tools/POPPLER/bin/icuin.dll', 'BINARY'),
            ('clr_loader/ffi.dll', 'C:/env/clr_loader/ffi.dll', 'BINARY'),
        ]
        actual = capture_recipe(rows)['exe'][0][2]
        self.assertEqual(actual, [rows[0], rows[4]])

    def test_translations_pruned_but_branding_and_runtime_data_remain(self):
        rows = [
            ('PySide6/translations/qtbase_zh_CN.qm', 'zh.qm', 'DATA'),
            ('PySide6/translations/qtbase_de.qm', 'de.qm', 'DATA'),
            ('src/ui/assets/branding/modifier.ico', 'modifier.ico', 'DATA'),
            ('data/Mono.Cecil/lib/net40/Mono.Cecil.dll', 'Mono.Cecil.dll', 'DATA'),
            ('VERSION', 'VERSION', 'DATA'),
        ]
        actual = capture_recipe(datas=rows)['exe'][0][3]
        self.assertEqual(actual, [rows[0], *rows[2:]])

    def test_analysis_excludes_unused_heavy_bindings_and_tk(self):
        excludes = set(capture_recipe()['analysis'][1]['excludes'])
        self.assertTrue({'PySide6.QtNetwork', 'PySide6.QtQml', 'PySide6.QtQuick',
                         'PySide6.QtWebEngineCore', 'PySide6.QtWebEngineWidgets',
                         'PySide6.QtTest', 'tkinter', '_tkinter'}.issubset(excludes))
        self.assertTrue(excludes.isdisjoint({'PySide6.QtCore', 'PySide6.QtGui',
                                            'PySide6.QtWidgets', 'PySide6.QtSvg',
                                            'clr', 'pythonnet', 'dnfile', 'dncil'}))
        # This says nothing about the current facade's temporary legacy graph.


class BuildScriptStaticContracts(unittest.TestCase):
    def setUp(self):
        self.source = (ROOT / 'build_portable.ps1').read_text(encoding='utf-8')

    def test_explicit_interpreter_and_every_python_step_share_resolved_path(self):
        # Deliberately static: catches one stage reverting to py/global Python.
        self.assertRegex(self.source, r'(?s)^param\(\s*\[string\]\$PythonExe\s*=\s*[\'\"]{2}\s*,\s*\[switch\]\$BuildOnly\s*\)')
        calls = re.findall(r'^\s*&\s+\$resolvedPythonExe\s+(.+)$', self.source, re.MULTILINE)
        self.assertEqual(len(calls), 6)
        expected = ('-c ', 'tools/run_validation.py', '-m PyInstaller ',
                    'src/test_arrival_margin.py', 'src/test_transit_independent.py',
                    'src/release_checks.py prepare ')
        for call, prefix in zip(calls, expected):
            self.assertTrue(call.startswith(prefix), call)
        launchers = re.findall(r'(?m)^\s*py\s+-3\.12\s+(.+)$', self.source)
        self.assertEqual(launchers, [])
        self.assertRegex(self.source, r'py -3\.12 -c [\'\"]import sys; print\(sys.executable\)[\'\"]')
        self.assertIn('Resolve-Path -LiteralPath $PythonExe', self.source)

    def test_source_and_candidate_guards_precede_validation_and_preserve_exe_evidence(self):
        clean = self.source.index("throw 'Commit source before building'")
        existing = self.source.index("throw 'Candidate exists; preserve it and inspect before rebuilding'")
        validation = self.source.index('& $resolvedPythonExe tools/run_validation.py') if '& $resolvedPythonExe tools/run_validation.py' in self.source else len(self.source)
        self.assertLess(clean, existing)
        self.assertLess(existing, validation)
        self.assertIn("-WindowStyle Hidden -PassThru -Wait", self.source)
        self.assertIn("'--packaged-smoke-test'", self.source)
        self.assertIn('src/test_arrival_margin.py --existing', self.source)
        self.assertIn('src/test_transit_independent.py', self.source)
        self.assertIn('src/release_checks.py prepare $candidate', self.source)
        self.assertIn("if ($process.ExitCode -ne 0)", self.source)
        self.assertNotIn('publish_release', self.source)


if __name__ == '__main__':
    unittest.main()
