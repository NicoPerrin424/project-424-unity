import tempfile
import unittest
from unittest.mock import patch
from browser_approval import BrowserApproval, LIFETIME, fingerprint


class BrowserApprovalTests(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.TemporaryDirectory()
        self.addCleanup(self.directory.cleanup)
        self.now = 10000
        self.boot = '1' * 32
        sample = patch('browser_approval.boot_clock', side_effect=lambda: (self.boot, lambda: self.now))
        sample.start()
        self.addCleanup(sample.stop)
        self.digest = fingerprint('https://www.perrinn.com', 'a' * 64)

    def approval(self):
        return BrowserApproval(self.directory.name)

    def test_restart_does_not_extend_expiry_and_calendar_changes_do_not_matter(self):
        approval = self.approval()
        self.assertTrue(approval.remember(self.digest))
        saved = approval.path.read_bytes()
        self.now += 1000
        for calendar in (0, 999999999999):
            with patch('browser_approval.time.time', return_value=calendar):
                self.assertTrue(self.approval().accepts(self.digest))
                self.assertFalse(approval.accepts('b' * 64))
        self.assertEqual(approval.path.read_bytes(), saved)
        self.now = 10000 + LIFETIME * 1000
        self.assertFalse(approval.accepts(self.digest))

    def test_reboot_rollback_revocation_and_old_records_require_consent(self):
        approval = self.approval()
        approval.remember(self.digest)
        self.boot = '2' * 32
        self.assertFalse(self.approval().accepts(self.digest))
        self.boot = '1' * 32
        self.now = 9999
        self.assertFalse(approval.accepts(self.digest))
        self.now = 10000
        approval.forget()
        self.assertFalse(approval.accepts(self.digest))
        approval.path.write_text(f'999999999999 {self.digest}\n')
        self.assertFalse(approval.accepts(self.digest))

    def test_unavailable_clock_cannot_remember(self):
        with patch('browser_approval.boot_clock', return_value=None):
            approval = self.approval()
        self.assertFalse(approval.remember(self.digest))
        self.assertFalse(approval.accepts(self.digest))
        self.assertFalse(approval.path.exists())

    def test_malformed_overlong_and_extended_records_fail_closed(self):
        approval = self.approval()
        approval.remember(self.digest)
        parts = approval.path.read_text().split()
        parts[3] = str(int(parts[3]) + 1)
        for record in (' '.join(parts)+'\n', 'x'*1024, '2 invalid\n'):
            approval.path.write_text(record)
            self.assertFalse(approval.accepts(self.digest))
