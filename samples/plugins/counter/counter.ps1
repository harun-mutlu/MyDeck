param(
    [string]$Do = 'show',
    [string]$Counter = 'coffee',
    [string]$Goal = '0',
    [string]$By = '1'
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

# Fields are typed by hand, so check them before use.
$name = $Counter.Trim()
if ($name -notmatch '^[\p{L}\p{Nd} _-]{1,40}$') { throw 'The counter name can only have letters, numbers, spaces, - and _' }

# Data lives outside the plugin folder. An update replaces that folder.
$dir = Join-Path $env:APPDATA 'MyDeck-counter'
$file = Join-Path $dir "$name.txt"
$count = 0
if (Test-Path -LiteralPath $file) { $count = [int](Get-Content -LiteralPath $file -Raw) }

switch ($Do) {
    'add' {
        $step = 0
        if (-not [int]::TryParse($By, [ref]$step)) { throw "'$By' is not a whole number" }
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
        Set-Content -LiteralPath $file -Value ($count + $step)
    }
    'reset' {
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
        Set-Content -LiteralPath $file -Value 0
    }
    'show' {
        $target = 0
        [void][int]::TryParse($Goal, [ref]$target)
        $tile = [ordered]@{ value = "$count"; sub = $name }
        if ($target -gt 0) {
            $tile.sub = "$name, goal $target"
            $tile.percent = [math]::Max(0, [math]::Min(1, $count / $target))
            if ($count -ge $target) { $tile.color = '#4ADE80' }
        }
        $tile | ConvertTo-Json -Compress
    }
    default { throw "Unknown command '$Do'" }
}
