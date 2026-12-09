"""Bounded package identity; no user data, cloud discovery or version polling."""
import hashlib
import json
import re
from pathlib import Path

SOURCES = ('serve.py', 'start_connection.py', 'release_store.py', 'native_consent.py', 'browser_approval.py', 'local_clock.py',
           'native_window.py', 'diagnostic_upload.py', 'crash_report.py', 'diagnostic_schema.json', 'launcher_version.py', 'installer_update.py', 'mac_launcher.py',
           'content_selection.py', 'release_build.py', 'launcher_update.py', 'update_signature.py', 'mac_update.py', 'lap_store.py', 'setup_mailbox.py', 'setup_defaults.py', 'setup_defaults_catalogue.json', 'game_radio.py', 'lap_setup.py', 'lap_package.py', 'reference_store.py', 'reference_fallback.py', 'driver_appearance.py', 'pair_session.py')


def launcher_id(root, platform, marker):
    root = Path(root)
    installed = root / 'launcher-id.txt'
    if installed.exists():
        if installed.stat().st_size > 65:raise ValueError('Invalid launcher package identity.')
        value = installed.read_text().strip()
        if not re.fullmatch('[a-f0-9]{64}', value):raise ValueError('Invalid launcher package identity.')
        return value
    names = SOURCES + (('release-windows.json', 'release-silverstone-windows.json', 'release-le-mans-windows.json', 'release-spa-francorchamps-windows.json')
                       if platform == 'windows' else ('release.json', 'release-silverstone.json', 'release-le-mans.json', 'release-spa-francorchamps.json'))
    files = {}
    for name in names:
        path = root / name
        if not path.exists():
            continue
        if path.stat().st_size > 256 * 1024:
            raise ValueError('Launcher configuration exceeds its limit.')
        files[name] = hashlib.sha256(path.read_bytes()).hexdigest()
    marker = Path(marker)
    if marker.stat().st_size > 1024:
        raise ValueError('Invalid base marker.')
    files['base'] = hashlib.sha256(marker.read_bytes()).hexdigest()
    payload = json.dumps({'platform': platform, 'protocol': 2, 'files': files}, sort_keys=True, separators=(',', ':'))
    return hashlib.sha256(payload.encode()).hexdigest()
