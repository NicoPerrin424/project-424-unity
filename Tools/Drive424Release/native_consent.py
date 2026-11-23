"""Native user confirmation for the fixed Drive 424 connection."""
import json
import os
from pathlib import Path
import sys


ORIGINS = frozenset(("https://perrinn.com", "https://www.perrinn.com", "http://localhost:4200", "http://127.0.0.1:4200"))


def command(origin, *, simulation="nordschleife", launcher_update=False, remember_browser=False):
    if simulation not in ('nordschleife','drive424'):
        raise ValueError('Unknown simulation.')
    circuits = 'Nordschleife, Silverstone and Le Mans' if simulation == 'drive424' else 'Nordschleife'
    message = ('Allow ' + origin + ' to download, update, open and stop Drive 424 ' + circuits + '? '
               'It can also read local Drive 424 lap summaries from today and export a selected lap when you press Post lap and record account-linked lap provenance locally. It can install compatible leaderboard laps for autopilot and reference timing when you launch. Only this fixed simulation application can be started. This connection lasts twenty minutes.')
    if launcher_update:
        message = ('Allow ' + origin + ' to download, update, open and stop Drive 424 ' + circuits +
                   ', and install verified PERRINN-signed Drive 424 launcher updates? '
                   'It can also read local Drive 424 lap summaries from today and export a selected lap when you press Post lap and record account-linked lap provenance locally. It can install compatible leaderboard laps for autopilot and reference timing when you launch. This connection lasts twenty minutes.')
    if sys.platform == 'darwin':
        if remember_browser:
            message += ' Remember 30 days allows silent reconnection for this browser and selected Team account on this origin.'
            return ['/usr/bin/osascript', '-e', 'activate', '-e',
                    'set answer to display dialog ' + json.dumps(message) +
                    ' with title "Drive 424" buttons {"Cancel", "Allow once", "Remember 30 days"} default button "Cancel" cancel button "Cancel" giving up after 30',
                    '-e', 'if gave up of answer then return "denied"',
                    '-e', 'if button returned of answer is "Remember 30 days" then return "remembered"',
                    '-e', 'if button returned of answer is "Allow once" then return "approved"',
                    '-e', 'return "denied"']
        return ['/usr/bin/osascript', '-e', 'activate', '-e',
                'set answer to display dialog ' + json.dumps(message) +
                ' with title "Drive 424" buttons {"Cancel", "Allow"} default button "Cancel" cancel button "Cancel" giving up after 30',
                '-e', 'if gave up of answer then return "denied"',
                '-e', 'if button returned of answer is "Allow" then return "approved"',
                '-e', 'return "denied"']
    if sys.platform == 'win32':
        powershell = Path(os.environ.get('SystemRoot', 'C:\\Windows')) / 'System32/WindowsPowerShell/v1.0/powershell.exe'
        if remember_browser:
            return [str(powershell), '-NoProfile', '-NonInteractive', '-Command', remember_dialog(message)]
        # Origins reach here only after exact allowlist validation; no browser-supplied commands.
        script = ("Add-Type -AssemblyName System.Windows.Forms; "
                  "$drive424Answer = [System.Windows.Forms.MessageBox]::Show('" + message +
                  "', 'Drive 424', 'YesNo', 'Question', 'Button2'); "
                  "if ($drive424Answer -eq 'Yes') { Write-Output 'approved' } else { Write-Output 'denied' }")
        return [str(powershell), '-NoProfile', '-NonInteractive', '-Command', script]
    raise RuntimeError('Native confirmation needs Windows or Mac.')


def remember_dialog(message):
    quoted = "'" + message.replace("'", "''") + "'"
    return f"""
Add-Type -AssemblyName System.Windows.Forms
$dialog = New-Object Windows.Forms.Form
$dialog.Text = 'Drive 424'
$dialog.AutoSize = $true
$dialog.AutoSizeMode = 'GrowAndShrink'
$dialog.FormBorderStyle = 'FixedDialog'
$dialog.StartPosition = 'CenterScreen'
$dialog.TopMost = $true
$dialog.MaximizeBox = $false
$dialog.MinimizeBox = $false
$layout = New-Object Windows.Forms.FlowLayoutPanel
$layout.AutoSize = $true
$layout.FlowDirection = 'TopDown'
$layout.WrapContents = $false
$layout.Padding = New-Object Windows.Forms.Padding(12)
$message = New-Object Windows.Forms.Label
$message.AutoSize = $true
$message.MaximumSize = New-Object Drawing.Size(420, 0)
$message.Text = {quoted}
$layout.Controls.Add($message)
$remember = New-Object Windows.Forms.CheckBox
$remember.Text = 'Remember this browser for 30 days'
$remember.AutoSize = $true
$layout.Controls.Add($remember)
$tip = New-Object Windows.Forms.ToolTip
$tip.SetToolTip($remember, 'To revoke approval, search Start for Drive 424 - Forget this browser.')
$buttons = New-Object Windows.Forms.FlowLayoutPanel
$buttons.AutoSize = $true
$yes = New-Object Windows.Forms.Button
$yes.Text = 'Yes'
$yes.DialogResult = 'Yes'
$no = New-Object Windows.Forms.Button
$no.Text = 'No'
$no.DialogResult = 'No'
$buttons.Controls.Add($yes)
$buttons.Controls.Add($no)
$layout.Controls.Add($buttons)
$dialog.Controls.Add($layout)
$dialog.AcceptButton = $no
$dialog.CancelButton = $no
$dialog.Add_Shown({{ $no.Select(); $dialog.Activate() }})
if ($dialog.ShowDialog() -eq 'Yes') {{
    if ($remember.Checked) {{ Write-Output 'remembered' }} else {{ Write-Output 'approved' }}
}} else {{ Write-Output 'denied' }}
$tip.Dispose()
$dialog.Dispose()
"""
