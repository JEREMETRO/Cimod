"""Isolated native file regression; original assertions and fixture remain shared."""
import unittest
from test_editor_transactions import TransactionTests

if __name__ == "__main__":
    unittest.main(defaultTest="TransactionTests.test_verified_commit_survives_staging_directory_cleanup_failure")
