import json
from pathlib import Path
import tempfile
import unittest
from crash_report import collect, MAX_TAIL, MAX_TECHNICAL, valid_symbol


class CrashReportTests(unittest.TestCase):
    def test_only_structured_technical_evidence_leaves_the_log(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            root.joinpath('player.log').write_text('User Nicolas user@example.com C:\\Users\\Nicolas secret=private\n'
                'Bearer private-token Firebase private-refresh-token\nCrash!!!\n'
                'Access violation at C:\\Users\\Nicolas\\private.dll\n'
                '0x00007ff12345 (UnityPlayer.dll) private message C:\\Users\\Nicolas\\file.cpp\n'
                '  at Perrinn.Drive424.Driver.Tick (System.String private) [0x0001] in C:\\Users\\Nicolas\\secret.cs:12\n'
                'NullReferenceException: private name and token\n')
            data = collect(root, 3221225477, 1.2345)
            encoded = json.dumps(data)
            for secret in ['Nicolas','user@example.com','private','Bearer','Firebase','Users','file.cpp','secret.cs']:
                self.assertNotIn(secret, encoded)
            self.assertEqual(data[0]['exitCode'], '0xc0000005')
            self.assertEqual(data[0]['elapsedSeconds'], 1.234)
            self.assertTrue(any(row.get('module') == 'UnityPlayer' for row in data))
            self.assertTrue(any(row.get('symbol') == 'Perrinn.Drive424.Driver.Tick' for row in data))

    def test_missing_logs_still_produce_a_crash_summary_before_unity_started(self):
        with tempfile.TemporaryDirectory() as directory:
            report = collect(directory, None, 0, 'launch-failed')
            self.assertEqual(len(report), 1)
            self.assertEqual(report[0]['reason'], 'launch-failed')
            self.assertEqual(report[0]['bytesRead'], 0)

    def test_scan_and_output_limits_and_symlinks(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            root.joinpath('player.log').write_text('secret\n'*(MAX_TAIL//2)+'\n'.join(f'0x{i:016x} (UnityPlayer)' for i in range(3000)))
            root.joinpath('player-output.log').symlink_to(root/'player.log')
            report = collect(root, -11, 99999)
            self.assertLessEqual(report[0]['bytesRead'], MAX_TAIL)
            self.assertEqual(len(report), MAX_TECHNICAL+1)
            self.assertTrue(report[0]['logTruncated'])
            self.assertTrue(report[0]['technicalTruncated'])
            self.assertEqual(report[0]['elapsedSeconds'], 14400)
            self.assertEqual(report[0]['exitCode'], '0xfffffff5')

    def test_symbol_validation_rejects_paths_credentials_and_free_text(self):
        for symbol in ['System.Exception', 'mono_jit_runtime_invoke', 'UnityEngine.Debug.Log']:
            self.assertTrue(valid_symbol(symbol))
        for symbol in ['C:\\Users\\Alice', 'Bearer token', 'Perrinn.FirebaseSecret', 'https://example.com', 'Perrinn.'+'x'*200]:
            self.assertFalse(valid_symbol(symbol))

    def test_unrecognized_stack_line_does_not_invalidate_other_crash_evidence(self):
        from crash_report import technical
        self.assertIsNone(technical('  at unknown personal text', 'player'))
        if hasattr(__import__('os'), 'mkfifo'):
            with tempfile.TemporaryDirectory() as directory:
                __import__('os').mkfifo(str(Path(directory)/'player.log'))
                self.assertEqual(collect(directory,-1,1)[0]['bytesRead'],0)

    def test_launch_categories_are_allowlisted_and_do_not_retain_error_text(self):
        from crash_report import launch_failure, LAUNCH_FAILURES
        for error,stage,expected in [(TimeoutError('private'), 'startup-wait', 'startup-timeout'),
                (OSError('Cancelled.'),'startup-wait','request-cancelled'),
                (ValueError('Unexpected connection data.'),'startup-wait','request-data'),
                (OSError('private C:/Users/Alice'),'process-start','process-start'),
                (ValueError('private'),'settings-mismatch','settings-mismatch'),
                (ValueError('private'),'Bearer secret','other')]:
            self.assertEqual(launch_failure(error,stage),expected)
        with tempfile.TemporaryDirectory() as directory:
            for category in LAUNCH_FAILURES:
                summary=collect(directory,-1,2,'launch-failed',launch_failure=category,process_was_running=False)[0]
                self.assertEqual(summary['launchFailure'],category);self.assertIs(summary['processWasRunning'],False)
            with self.assertRaises(ValueError):collect(directory,None,1,'launch-failed',launch_failure='private',process_was_running=True)
