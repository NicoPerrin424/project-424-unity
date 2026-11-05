"""Offline checks for credential isolation and the Onshape download boundary."""

import io
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
from urllib.error import HTTPError

import onshape


class CredentialTests(unittest.TestCase):
    def test_refuses_project_and_other_git_repositories(self):
        with self.assertRaises(onshape.OnshapeError):
            onshape.credential_path(onshape.REPO / 'Private/onshape-credentials.json')
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            (root / '.git').write_text('gitdir: elsewhere')
            with self.assertRaises(onshape.OnshapeError):
                onshape.credential_path(root / 'config/credentials.json')

    def test_hidden_setup_saves_owner_only_file_and_never_echoes_keys(self):
        with tempfile.TemporaryDirectory() as temporary:
            path = Path(temporary) / 'config/credentials.json'
            output = io.StringIO()
            with patch.object(onshape, 'credential_path', return_value=path), \
                    patch.object(onshape.sys.stdin, 'isatty', return_value=True), \
                    patch.object(onshape.getpass, 'getpass', side_effect=['fake-access', 'fake-secret']), \
                    patch('sys.stdout', output):
                onshape.configure()
            self.assertEqual(path.stat().st_mode & 0o777, 0o600)
            self.assertEqual(path.parent.stat().st_mode & 0o777, 0o700)
            self.assertEqual(onshape.load_credentials(path), ('fake-access', 'fake-secret'))
            self.assertNotIn('fake-access', output.getvalue())
            self.assertNotIn('fake-secret', output.getvalue())

    def test_rejects_credentials_readable_by_other_users(self):
        with tempfile.TemporaryDirectory() as temporary:
            path = Path(temporary) / 'credentials.json'
            path.write_text(json.dumps({'access_key': 'fake-access', 'secret_key': 'fake-secret'}))
            path.chmod(0o644)
            with self.assertRaisesRegex(onshape.OnshapeError, '0600'):
                onshape.load_credentials(path)


class RequestTests(unittest.TestCase):
    def setUp(self):
        self.client = onshape.Client('fake-access', 'fake-secret')

    def test_authenticated_request_uses_signature_without_secret_in_request(self):
        with patch.object(self.client.opener, 'open', return_value=io.BytesIO(b'{"ok":true}')) as send:
            self.assertEqual(self.client.request('/api/v12/documents/example'), {'ok': True})
        request = send.call_args.args[0]
        self.assertEqual(request.full_url, 'https://cad.onshape.com/api/v12/documents/example')
        self.assertTrue(request.get_header('Authorization').startswith('On fake-access:HmacSHA256:'))
        self.assertNotIn('fake-secret', repr(request.header_items()))
        self.assertIsNone(request.data)

    def test_http_errors_do_not_disclose_server_body_or_credentials(self):
        error = HTTPError('https://cad.onshape.com', 401, 'fake-secret', {}, io.BytesIO(b'fake-access fake-secret'))
        with patch.object(self.client.opener, 'open', side_effect=error):
            with self.assertRaises(onshape.OnshapeError) as caught:
                self.client.request('/api/v12/documents/example')
        self.assertIn('401', str(caught.exception))
        self.assertNotIn('fake-secret', str(caught.exception))
        self.assertNotIn('fake-access', str(caught.exception))

    def test_redirect_does_not_forward_authorization(self):
        handler = onshape.NoRedirect()
        self.assertIsNone(handler.redirect_request(None, None, 307, '', {}, 'https://other.example'))
        error = HTTPError('https://cad.onshape.com', 307, '', {'Location': 'https://other.example'}, io.BytesIO())
        with patch.object(self.client.opener, 'open', side_effect=error) as send:
            with self.assertRaisesRegex(onshape.OnshapeError, 'without forwarding'):
                self.client.request('/api/v12/documents/example')
        self.assertEqual(send.call_count, 1)

    def test_refuses_arbitrary_request_targets_and_source_hosts(self):
        with patch.object(self.client.opener, 'open') as send:
            with self.assertRaises(onshape.OnshapeError):
                self.client.request('https://other.example/api/v12/documents')
        send.assert_not_called()
        with self.assertRaises(onshape.OnshapeError):
            onshape.assembly_path(onshape.SOURCE.replace('cad.onshape.com', 'other.example'))


class DownloadTests(unittest.TestCase):
    def test_download_polls_and_preserves_archive_without_changing_cad(self):
        responses = [
            {'id': 'a' * 24, 'requestState': 'ACTIVE'},
            {'requestState': 'DONE', 'resultExternalDataIds': ['b' * 24]},
            io.BytesIO(b'PK\x03\x04example-archive'),
        ]
        client = onshape.Client('fake-access', 'fake-secret')
        document, path = onshape.assembly_path(onshape.SOURCE)
        with tempfile.TemporaryDirectory() as temporary:
            folder = Path(temporary)
            with patch.object(client, 'request', side_effect=responses) as request, \
                    patch.object(onshape.time, 'sleep'), patch('sys.stdout', io.StringIO()):
                onshape.download(client, path, document, folder, 'MEDIUM', 30)
            self.assertEqual((folder / 'geometry-1.zip').read_bytes(), b'PK\x03\x04example-archive')
            self.assertFalse(list(folder.glob('*.part')))
            export = request.call_args_list[0]
            self.assertFalse(export.args[1]['storeInDocument'])
            self.assertEqual(export.args[1]['meshParams']['resolution'], 'MEDIUM')
            self.assertTrue(request.call_args_list[1].args[0].startswith('/api/v12/translations/'))


if __name__ == '__main__':
    unittest.main()
