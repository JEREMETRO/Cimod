"""Run the complete legacy stage upgrade lifecycle in its own process."""
import unittest
from test_stage_independence import StageIndependenceTests

if __name__ == '__main__':
    unittest.main(defaultTest='StageIndependenceTests.test_known_legacy_stage_upgrades_before_operating_time_save', verbosity=2)
