# Lights: which of these programs are running.
#tr Durum ışıkları: bu programların hangisi açık.
param([string]$Programs = 'explorer')
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = 'Stop'

$items = foreach ($name in $Programs -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ }) {
    $on = [bool](Get-Process -Name $name -ErrorAction SilentlyContinue)
    # good is a green light, bad is red, wait is grey.
    #tr good yeşil, bad kırmızı, wait gri ışıktır.
    @{ name = $name; value = $(if ($on) { 'Running' } else { 'Closed' }); state = $(if ($on) { 'good' } else { 'wait' }) }
}
@{ layout = 'status'; items = @($items); empty = 'No programs' } | ConvertTo-Json -Compress -Depth 4
