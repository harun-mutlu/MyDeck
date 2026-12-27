# One big value: how full a drive is.
#tr Tek büyük değer: bir diskin ne kadar dolu olduğu.
param([string]$Drive = 'C', [string]$Used = 'false')
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = 'Stop'

$d = Get-PSDrive -Name $Drive -PSProvider FileSystem
$full = $d.Used / ($d.Used + $d.Free)
# A switch arrives as the text true or false.
#tr Aç / kapa ayarı true ya da false yazısı olarak gelir.
$bytes = if ($Used -eq 'true') { $d.Used } else { $d.Free }

# value is the big text, sub the small line, percent the bar (0 to 1).
#tr value büyük yazı, sub altındaki küçük satır, percent alttaki çubuktur (0 ile 1 arası).
$tile = @{ value = '{0:N0} GB' -f ($bytes / 1GB); sub = "${Drive}:"; percent = $full }
if ($full -gt 0.9) { $tile.color = '#FF3D5A' }
$tile | ConvertTo-Json -Compress
