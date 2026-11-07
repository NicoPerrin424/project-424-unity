"""Native user confirmation for the fixed Drive 424 connection."""
import json
import os
from pathlib import Path
import sys


ORIGINS = frozenset(("https://perrinn.com", "https://www.perrinn.com", "http://localhost:4200", "http://127.0.0.1:4200"))


def command(origin, *, simulation="nordschleife", launcher_update=False):
    if simulation not in ('nordschleife','drive424'):
        raise ValueError('Unknown simulation.')
    circuits = 'Nordschleife and Silverstone' if simulation == 'drive424' else 'Nordschleife'
    message = ('Allow ' + origin + ' to download, update, open and stop Drive 424 ' + circuits + '? '
               'Only this fixed simulation application can be started. This connection lasts twenty minutes.')
    if launcher_update:
        message = ('Allow ' + origin + ' to download, update, open and stop Drive 424 ' + circuits +
                   ', and install verified PERRINN-signed Drive 424 launcher updates? '
                   'This connection lasts twenty minutes.')
    if sys.platform == 'darwin':
        return ['/usr/bin/osascript', '-e', 'activate', '-e',
                'set answer to display dialog ' + json.dumps(message) +
                ' with title "Drive 424" buttons {"Cancel", "Allow"} default button "Cancel" cancel button "Cancel" giving up after 30',
                '-e', 'if gave up of answer then return "denied"',
                '-e', 'if button returned of answer is "Allow" then return "approved"',
                '-e', 'return "denied"']
    if sys.platform == 'win32':
        powershell = Path(os.environ.get('SystemRoot', 'C:\\Windows')) / 'System32/WindowsPowerShell/v1.0/powershell.exe'
        # Origins reach here only after exact allowlist validation; no browser-supplied commands.
        script = ("Add-Type -AssemblyName System.Windows.Forms; "
                  "$drive424Answer = [System.Windows.Forms.MessageBox]::Show('" + message +
                  "', 'Drive 424', 'YesNo', 'Question', 'Button2'); "
                  "if ($drive424Answer -eq 'Yes') { Write-Output 'approved' } else { Write-Output 'denied' }")
        return [str(powershell), '-NoProfile', '-NonInteractive', '-Command', script]
    raise RuntimeError('Native confirmation needs Windows or Mac.')
