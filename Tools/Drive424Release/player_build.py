"""Reject development-player connections before building a normal installer."""
from pathlib import Path


def verify_release_player(data):
    config = Path(data)/'boot.config'
    if not config.is_file() or config.stat().st_size > 64 * 1024:
        raise ValueError('Release player requires a boot.config no larger than 64 KiB.')
    for line in config.read_text(encoding='utf-8-sig').splitlines():
        key, separator, value = line.strip().partition('=')
        if separator:
            # Check each entry so a duplicate cannot hide an enabled listener.
            value = value.strip().lower()
            key = key.strip()
            if (key == 'player-connection-mode' and value not in ('', 'none')
                    or key in ('player-connection-debug', 'wait-for-native-debugger') and value != '0'):
                raise ValueError('Development player connections are not allowed in a release. '
                                 'Rebuild the base with the normal release builder; do not edit boot.config.')
