# Several values with bars: how full every drive is.
#tr Çubuklu birkaç değer: her diskin doluluğu.
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = 'Stop'

$items = foreach ($d in Get-CimInstance Win32_LogicalDisk -Filter 'DriveType = 3' | Where-Object Size) {
    $full = 1 - $d.FreeSpace / $d.Size
    # state colours the entry: good, warn, bad or wait. $null means there's nothing to say.
    #tr state satırı renklendirir: good, warn, bad ya da wait. Söylenecek bir şey yoksa $null.
    $state = if ($full -gt 0.95) { 'bad' } elseif ($full -gt 0.85) { 'warn' } else { $null }
    @{ name = $d.DeviceID; percent = $full; state = $state }
}
# @( ) keeps a single entry a list.
#tr @( ) tek satır olsa bile onu liste olarak gönderir.
@{ layout = 'values'; items = @($items) } | ConvertTo-Json -Compress -Depth 4
