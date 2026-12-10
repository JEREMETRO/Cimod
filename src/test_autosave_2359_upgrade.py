"""Bounded strict upgrade of the reviewed 23:59 hotfix, with all three legacy cases."""
import base64
import unittest
from unittest.mock import patch
import test_autosave_name_upgrade as base


def reviewed_template():
    from autosave_legacy_2359 import BLOB
    stream = base.MemoryStream(base.Array[base.Byte](base64.b64decode(BLOB)))
    return base.AssemblyDefinition.ReadAssembly(stream), stream


class BeforeMultiplayerUpgradeTests(base.MidnightUpgradeTests):
    def setUp(self):
        replacement = patch('test_autosave_name_upgrade.legacy_template', side_effect=reviewed_template)
        replacement.start()
        self.addCleanup(replacement.stop)


if __name__ == '__main__':
    unittest.main()
