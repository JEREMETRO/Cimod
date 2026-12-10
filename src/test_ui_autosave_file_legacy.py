"""Run the complete autosave preview upgrade lifecycle separately."""
import unittest
from test_ui_autosave_file import AutosaveFileTests

if __name__ == '__main__':
    unittest.main(defaultTest='AutosaveFileTests.test_legacy_preview_upgrades_on_save_all_and_preserves_exact_repair_scope', verbosity=2)
