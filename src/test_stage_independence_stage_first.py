"""Run the complete stage-first operating-time lifecycle in its own process."""
import unittest
from test_stage_independence import StageIndependenceTests

if __name__ == '__main__':
    unittest.main(defaultTest='StageIndependenceTests.test_stage_first_operating_switches_and_parameter_saves_preserve_stage', verbosity=2)
