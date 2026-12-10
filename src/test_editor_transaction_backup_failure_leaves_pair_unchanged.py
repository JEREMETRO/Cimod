"""Isolated native file regression; original assertions and fixture remain shared."""
import unittest
from test_editor_transactions import TransactionTests

if __name__ == "__main__":
    unittest.main(defaultTest="TransactionTests.test_backup_failure_leaves_pair_unchanged")
