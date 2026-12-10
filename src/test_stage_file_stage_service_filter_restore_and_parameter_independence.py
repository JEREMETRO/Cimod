"""Isolated native file regression; original assertions and fixture remain shared."""
import unittest
from test_stage_ui_integration import StageFileTests

if __name__ == "__main__":
    unittest.main(defaultTest="StageFileTests.test_stage_service_filter_restore_and_parameter_independence")
