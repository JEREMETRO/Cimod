"""Isolated native file regression; original assertions and fixture remain shared."""
import unittest
from test_editor_transactions import TransactionTests

if __name__ == "__main__":
    unittest.main(defaultTest="TransactionTests.test_unknown_commit_cleanup_keeps_complete_outer_recovery_pair")
