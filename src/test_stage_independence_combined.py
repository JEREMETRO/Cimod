"""Run the real combined stage/operating-time save in its own process."""
import unittest
from test_stage_independence import StageIndependenceTests

if __name__ == '__main__':
    unittest.main(defaultTest='StageIndependenceTests.test_combined_save_records_both_switches_and_metadata', verbosity=2)
