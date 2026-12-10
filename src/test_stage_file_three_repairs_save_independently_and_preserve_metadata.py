"""Isolated native file regression; original assertions and fixture remain shared."""
import unittest
from test_stage_ui_integration import StageFileTests

if __name__ == "__main__":
    unittest.main(defaultTest="StageFileTests.test_three_repairs_save_independently_and_preserve_metadata")
