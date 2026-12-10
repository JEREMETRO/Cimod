"""Isolated native file regression; original assertions and fixture remain shared."""
import unittest
from test_editor_transactions import TransactionTests

if __name__ == "__main__":
    unittest.main(defaultTest="TransactionTests.test_all_changes_commits_selected_daily_transit_weights_and_fixes")
