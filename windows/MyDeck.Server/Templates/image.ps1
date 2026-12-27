# A picture: the newest one in a folder.
#tr Bir resim: klasördeki en yeni resim.
param([string]$Folder)
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = 'Stop'

$picture = Get-ChildItem -LiteralPath $Folder -File -ErrorAction SilentlyContinue |
    Where-Object { $_.Extension -in '.png', '.jpg', '.jpeg', '.bmp' } | Sort-Object LastWriteTime -Descending | Select-Object -First 1

# image is a file path, not a web address. note is the small text in the corner.
#tr image dosya yoludur, internet adresi olmaz. note köşedeki küçük yazıdır.
if ($picture) { $tile = @{ layout = 'image'; image = $picture.FullName; note = $picture.LastWriteTime.ToString('HH:mm') } }
else { $tile = @{ layout = 'image'; empty = 'No pictures' } }
$tile | ConvertTo-Json -Compress
