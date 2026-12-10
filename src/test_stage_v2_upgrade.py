import unittest
from test_stage_independence import StageIndependenceTests
if __name__=='__main__':
    unittest.main(defaultTest=[
        'StageIndependenceTests.test_independent_v2_template_upgrades_and_removes_exactly',
        'StageIndependenceTests.test_c14_stage_upgrades_and_removes_exactly',
        'StageIndependenceTests.test_published_v027_stage_validates_upgrades_and_removes_exactly',
    ], verbosity=2)
