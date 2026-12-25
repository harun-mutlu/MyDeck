param(
    [ValidateSet('sleep', 'restart', 'shutdown', 'cancel', 'logoff')][string]$Do,
    [string]$Delay = '15'
)
# MyDeck plugin: power actions.
$ErrorActionPreference = 'Stop'
$seconds = 15
if ([int]::TryParse($Delay.Trim(), [ref]$seconds)) { $seconds = [math]::Max(0, [math]::Min(600, $seconds)) } else { $seconds = 15 }

switch ($Do) {
    'sleep' {
        Add-Type -AssemblyName System.Windows.Forms
        [System.Windows.Forms.Application]::SetSuspendState([System.Windows.Forms.PowerState]::Suspend, $false, $false) | Out-Null
    }
    'restart' { & shutdown.exe /r /t $seconds /c "MyDeck: restarting in $seconds s" }
    'shutdown' { & shutdown.exe /s /t $seconds /c "MyDeck: shutting down in $seconds s" }
    'cancel' { & shutdown.exe /a }
    'logoff' { & shutdown.exe /l }
}
