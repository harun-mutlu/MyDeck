# Everything on one tile: state, rings, small values and a graph.
#tr Hepsi tek kartta: durum, halkalar, küçük değerler ve grafik.
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = 'Stop'

$os = Get-CimInstance Win32_OperatingSystem
$cpu = (Get-CimInstance Win32_Processor | Measure-Object LoadPercentage -Average).Average
$memory = 1 - $os.FreePhysicalMemory / $os.TotalVisibleMemorySize
$up = (Get-Date) - $os.LastBootUpTime

$tile = @{
    layout = 'summary'
    # state colours the whole tile, status is the text next to the title.
    #tr state bütün kartı renklendirir, status başlığın yanındaki yazıdır.
    state = 'good'
    status = 'All good'
    # Entries with a percent become rings, the others small values.
    #tr percent verilen satırlar halka, ötekiler küçük değer olur.
    items = @(
        @{ name = 'CPU'; percent = $cpu / 100 }
        @{ name = 'Memory'; percent = $memory }
        @{ name = 'Uptime'; value = '{0}d {1}h' -f $up.Days, $up.Hours }
    )
    # This number becomes the graph.
    #tr Bu sayı grafiğe dönüşür.
    numberName = 'CPU'
    number = $cpu
    unit = '%'
}
if ($memory -gt 0.9) { $tile.state = 'warn'; $tile.status = 'Memory almost full' }
$tile | ConvertTo-Json -Compress -Depth 4
