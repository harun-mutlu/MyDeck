param(
    [ValidateSet('uptime', 'battery', 'disk')][string]$Show = 'uptime',
    [string]$Drive = 'C'
)
# MyDeck plugin: small system facts. Prints one JSON line for the tile.
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = 'Stop'

function Out-Tile($value, $sub, $color, $percent) {
    $o = [ordered]@{ value = $value; sub = $sub }
    if ($color) { $o.color = $color }
    if ($null -ne $percent) { $o.percent = [math]::Round([double]$percent, 3) }
    $o | ConvertTo-Json -Compress
}

switch ($Show) {
    'uptime' {
        $boot = (Get-CimInstance -ClassName Win32_OperatingSystem).LastBootUpTime
        $up = (Get-Date) - $boot
        $text = if ($up.TotalDays -ge 1) { '{0}d {1}h' -f [int][math]::Floor($up.TotalDays), $up.Hours } else { '{0}h {1}m' -f $up.Hours, $up.Minutes }
        $since = $boot.ToString('g')
        Out-Tile $text "since $since" $null $null
    }
    'battery' {
        $b = Get-CimInstance -ClassName Win32_Battery | Select-Object -First 1
        if (-not $b) { Out-Tile '—' 'no battery' '#8A94A6' $null; return }
        $pct = [int]$b.EstimatedChargeRemaining
        $plugged = $b.BatteryStatus -in 2, 6, 7, 8, 9
        $color = if ($pct -le 15) { '#FF3D5A' } elseif ($pct -le 35) { '#FFB000' } else { '#4ADE80' }
        Out-Tile "$pct%" $(if ($plugged) { 'plugged in' } else { 'on battery' }) $color ($pct / 100)
    }
    'disk' {
        $letter = ($Drive.Trim().TrimEnd(':', '\') + 'C')[0]
        $d = Get-PSDrive -Name $letter -PSProvider FileSystem -ErrorAction SilentlyContinue
        if (-not $d) { Out-Tile '—' "no drive ${letter}:" '#FF3D5A' $null; return }
        $total = $d.Used + $d.Free
        $usedPct = if ($total -gt 0) { $d.Used / $total } else { 0 }
        $color = if ($usedPct -ge 0.92) { '#FF3D5A' } elseif ($usedPct -ge 0.8) { '#FFB000' } else { '#4ADE80' }
        Out-Tile ('{0:N0} GB free' -f ($d.Free / 1GB)) ('{0}: · {1:N0} GB' -f $letter, ($total / 1GB)) $color $usedPct
    }
}
