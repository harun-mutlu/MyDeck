param(
    [Parameter(Mandatory)][ValidateSet('keys', 'open')][string]$Do,
    [string]$Keys = '',
    [string]$Link = ''
)
$ErrorActionPreference = 'Stop'
function Stop-WithError([string]$Message) { [Console]::Error.WriteLine($Message); exit 1 }

if ($Do -eq 'open') {
    $Link = $Link.Trim()
    if (-not $Link) { $path = '@me' }
    elseif ($Link -cmatch '^(?:https://(?:ptb\.|canary\.)?discord\.com|discord://-)/channels/((?:@me|\d+)(?:/\d+){0,2})/?$') { $path = $Matches[1] }
    else { Stop-WithError 'This is not a Discord channel link. Right-click the channel in Discord and choose Copy Link.' }
    try { Start-Process "discord://-/channels/$path" } catch { Stop-WithError 'Discord is not installed.' }
    exit 0
}

$names = @{ ctrl = 0x11; control = 0x11; alt = 0x12; shift = 0x10; win = 0x5B; space = 0x20; insert = 0x2D; delete = 0x2E
            home = 0x24; end = 0x23; pageup = 0x21; pagedown = 0x22; pause = 0x13; scrolllock = 0x91 }
$codes = foreach ($key in $Keys.ToLowerInvariant().Split('+')) {
    $key = $key.Trim()
    if ($names.ContainsKey($key)) { $names[$key] }
    elseif ($key -cmatch '^f([1-9]|1\d|2[0-4])$') { 0x6F + [int]$Matches[1] }
    elseif ($key -cmatch '^[a-z0-9]$') { [int][char]$key.ToUpperInvariant() }
    else { Stop-WithError "Unknown key: '$key'. Write it like ctrl+alt+shift+m." }
}

Add-Type -Namespace MyDeck -Name Keyboard -MemberDefinition @'
[DllImport("user32.dll")] public static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
[DllImport("user32.dll")] public static extern uint MapVirtualKey(uint code, uint type);
[DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
'@
function Send-Key([int]$Code, [bool]$Up) {
    $flags = 0
    if ($Code -in 0x21, 0x22, 0x23, 0x24, 0x2D, 0x2E, 0x5B) { $flags = 1 }
    if ($Up) { $flags = $flags -bor 2 }
    [MyDeck.Keyboard]::keybd_event($Code, [MyDeck.Keyboard]::MapVirtualKey($Code, 0), $flags, [UIntPtr]::Zero)
}
$codes = @($codes)
try {
    foreach ($code in $codes) { Send-Key $code $false }
    # Discord can miss a key that is released in the same instant.
    Start-Sleep -Milliseconds 60
    # Windows drops the keys without an error when the window in front has more rights than MyDeck.
    $arrived = [MyDeck.Keyboard]::GetAsyncKeyState($codes[-1]) -lt 0
}
finally {
    [array]::Reverse($codes)
    foreach ($code in $codes) { Send-Key $code $true }
}
if (-not $arrived) { Stop-WithError 'The window in front did not let the keys through. Some games and programs running as administrator do this.' }
