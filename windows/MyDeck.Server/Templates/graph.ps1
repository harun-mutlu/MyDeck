# A number and its graph: how fast an address answers.
#tr Bir sayı ve grafiği: bir adresin ne kadar hızlı cevap verdiği.
param([string]$Address = '1.1.1.1')
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = 'Stop'

$ms = $null
try {
    $reply = (New-Object System.Net.NetworkInformation.Ping).Send($Address, 1500)
    if ($reply.Status -eq 'Success') { $ms = [int]$reply.RoundtripTime }
} catch { }

# Send only the number of this moment. MyDeck remembers the old ones and draws the graph.
# $null leaves a gap in it.
#tr Yalnız o anki sayıyı gönder. Eskileri MyDeck hatırlar ve grafiği çizer.
#tr $null gönderirsen grafikte boşluk kalır.
$state = if ($null -eq $ms) { 'bad' } elseif ($ms -gt 100) { 'warn' } else { $null }
@{ layout = 'graph'; number = $ms; unit = 'ms'; state = $state } | ConvertTo-Json -Compress
