param([ValidateSet('toggle', 'dark', 'light', 'current')][string]$Mode = 'current')
# MyDeck plugin: Windows light / dark mode.
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = 'Stop'
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'

$light = (Get-ItemProperty -Path $key -Name AppsUseLightTheme -ErrorAction SilentlyContinue).AppsUseLightTheme -ne 0

if ($Mode -eq 'current') {
    if ($light) { @{ value = 'Light'; sub = 'Windows'; color = '#FFB000' } | ConvertTo-Json -Compress }
    else { @{ value = 'Dark'; sub = 'Windows'; color = '#7C8BFF' } | ConvertTo-Json -Compress }
    return
}

$wantLight = switch ($Mode) { 'toggle' { -not $light } 'light' { $true } default { $false } }
$v = [int]$wantLight
Set-ItemProperty -Path $key -Name AppsUseLightTheme -Value $v -Type DWord
Set-ItemProperty -Path $key -Name SystemUsesLightTheme -Value $v -Type DWord

# Tell open windows and the taskbar that the theme changed.
if (-not ('MyDeckTheme.Native' -as [type])) {
    Add-Type -Namespace MyDeckTheme -Name Native -MemberDefinition @'
[DllImport("user32.dll", CharSet = CharSet.Unicode)]
public static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, UIntPtr wParam, string lParam, uint flags, uint timeout, out UIntPtr result);
'@
}
$r = [UIntPtr]::Zero
[MyDeckTheme.Native]::SendMessageTimeout([IntPtr]0xFFFF, 0x001A, [UIntPtr]::Zero, 'ImmersiveColorSet', 2, 1000, [ref]$r) | Out-Null
