"""Run autosave failure rollback and retained draft assertions separately."""
import unittest
from test_ui_autosave_file import AutosaveFileTests

if __name__ == '__main__':
    unittest.main(defaultTest='AutosaveFileTests.test_autosave_backend_failure_keeps_original_pair_and_drafts', verbosity=2)
