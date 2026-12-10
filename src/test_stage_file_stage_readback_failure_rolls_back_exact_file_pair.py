"""Isolated native file regression; original assertions and fixture remain shared."""
import unittest
from test_stage_ui_integration import StageFileTests

if __name__ == "__main__":
    unittest.main(defaultTest="StageFileTests.test_stage_readback_failure_rolls_back_exact_file_pair")
