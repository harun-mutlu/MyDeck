param(
    [ValidateSet('summary', 'disks', 'memory', 'answer', 'online', 'picture', 'open-address', 'open-folder', 'task-manager')][string]$Show = 'summary',
    [string]$Text = ''
)
# MyDeck plugin: one data tile for each ready-made layout. Prints one JSON line.
# The open-... parts and task-manager are actions, for buttons inside the tiles.
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = 'Stop'

function Out-Tile($tile) { $tile | ConvertTo-Json -Compress -Depth 4 }

# How worried should the user be? Under the first limit there's nothing to say.
function Get-State($part, $warn, $bad) {
    if ($part -ge $bad) { 'bad' } elseif ($part -ge $warn) { 'warn' } else { $null }
}

function Get-Drives {
    Get-CimInstance -ClassName Win32_LogicalDisk -Filter 'DriveType = 3' | Where-Object { $_.Size -gt 0 }
}

# The first error line is what the tablet shows when a button doesn't work.
function Stop-Action($text) { [Console]::Error.WriteLine($text); exit 1 }

function Send-Ping($address) {
    $ping = New-Object System.Net.NetworkInformation.Ping
    try { $reply = $ping.Send($address, 1500) } catch { return $null }
    if ($reply.Status -eq 'Success') { [int]$reply.RoundtripTime } else { $null }
}

switch ($Show) {
    'summary' {
        $os = Get-CimInstance -ClassName Win32_OperatingSystem
        $cpu = (Get-CimInstance -ClassName Win32_Processor | Measure-Object -Property LoadPercentage -Average).Average / 100
        $memory = 1 - $os.FreePhysicalMemory / $os.TotalVisibleMemorySize
        $system = Get-Drives | Where-Object { $_.DeviceID -eq $env:SystemDrive }
        $disk = 1 - $system.FreeSpace / $system.Size
        $net = (Get-CimInstance -ClassName Win32_PerfFormattedData_Tcpip_NetworkInterface | Measure-Object -Property BytesTotalPersec -Sum).Sum
        $up = (Get-Date) - $os.LastBootUpTime
        $diskState = Get-State $disk 0.85 0.95
        $memoryState = Get-State $memory 0.85 0.95
        $state = 'good'; $status = 'All good'
        if ($memoryState) { $state = $memoryState; $status = 'Memory almost full' }
        if ($diskState -and $state -ne 'bad') { $state = $diskState; $status = 'Disk filling up' }
        Out-Tile @{
            layout = 'summary'; state = $state; status = $status
            items = @(
                @{ name = 'CPU'; percent = $cpu }
                @{ name = 'Memory'; percent = $memory; state = $memoryState }
                @{ name = 'Disk'; percent = $disk; state = $diskState }
                @{ name = 'Free space'; value = '{0:N0} GB' -f ($system.FreeSpace / 1GB) }
                @{ name = 'Free memory'; value = '{0:N1} GB' -f ($os.FreePhysicalMemory / 1MB) }
                @{ name = 'Uptime'; value = '{0}d {1}h' -f $up.Days, $up.Hours }
            )
            # MyDeck remembers the numbers and draws them as a graph.
            numberName = 'Network'; number = [math]::Round($net / 1MB, 1); unit = 'MB/s'
        }
    }
    'disks' {
        $items = foreach ($d in Get-Drives) {
            $used = 1 - $d.FreeSpace / $d.Size
            @{ id = $d.DeviceID; name = '{0} {1:N0} GB free' -f $d.DeviceID, ($d.FreeSpace / 1GB); percent = $used; state = Get-State $used 0.85 0.95 }
        }
        Out-Tile @{ layout = 'values'; items = @($items) }
    }
    'memory' {
        $items = Get-Process | Group-Object -Property ProcessName | ForEach-Object {
            [pscustomobject]@{ Name = $_.Name; Size = ($_.Group | Measure-Object -Property WorkingSet64 -Sum).Sum }
        } | Sort-Object -Property Size -Descending | Select-Object -First 10 | ForEach-Object {
            @{ name = $_.Name; value = '{0:N1} GB' -f ($_.Size / 1GB) }
        }
        Out-Tile @{ layout = 'list'; items = @($items) }
    }
    'answer' {
        # No answer means number = null, which leaves a gap in the graph.
        $ms = Send-Ping $Text.Trim()
        $state = if ($null -eq $ms) { 'bad' } else { Get-State $ms 60 120 }
        Out-Tile @{ layout = 'graph'; number = $ms; unit = 'ms'; state = $state }
    }
    'online' {
        $items = foreach ($address in $Text -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ }) {
            $ms = Send-Ping $address
            if ($null -eq $ms) { @{ name = $address; value = 'No answer'; state = 'bad' } }
            elseif ($ms -ge 200) { @{ name = $address; value = 'Slow'; state = 'warn' } }
            else { @{ name = $address; value = "$ms ms"; state = 'good' } }
        }
        Out-Tile @{ layout = 'status'; items = @($items); empty = 'Add an address' }
    }
    'picture' {
        if (-not (Test-Path -LiteralPath $Text -PathType Container)) { throw 'There is no such folder' }
        $file = Get-ChildItem -LiteralPath $Text -File | Where-Object { $_.Extension -in '.png', '.jpg', '.jpeg', '.bmp' } |
            Sort-Object -Property LastWriteTime -Descending | Select-Object -First 1
        if (-not $file) { Out-Tile @{ layout = 'image'; empty = 'No pictures yet' }; return }
        Out-Tile @{ layout = 'image'; image = $file.FullName; note = $file.LastWriteTime.ToString('g') }
    }
    'open-address' {
        # MyDeck puts the tapped row here. Only open it if it really is an address.
        $address = "$env:MYDECK_ROW".Trim()
        if ([Uri]::CheckHostName($address) -eq 'Unknown') { Stop-Action 'That is not an address' }
        Start-Process "http://$address"
    }
    'open-folder' {
        if (-not (Test-Path -LiteralPath $Text -PathType Container)) { Stop-Action 'There is no such folder' }
        Start-Process -FilePath explorer.exe -ArgumentList "`"$((Resolve-Path -LiteralPath $Text).Path)`""
    }
    'task-manager' { Start-Process taskmgr.exe }
}
