"""Isolated native file regression; original assertions and fixture remain shared."""
import unittest
from test_editor_transactions import TransactionTests

if __name__ == "__main__":
    unittest.main(defaultTest="TransactionTests.test_failed_readback_and_restore_second_replace_keep_exact_original_pair")
