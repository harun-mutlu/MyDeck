# Lines under each other: the newest files in a folder.
#tr Alt alta satırlar: bir klasördeki en yeni dosyalar.
param([string]$Folder, [int]$Count = 6)
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $Folder)) { throw "There's no folder $Folder" }
$items = Get-ChildItem -LiteralPath $Folder -File | Sort-Object LastWriteTime -Descending | Select-Object -First $Count | ForEach-Object {
    # The first text is the line itself, value is the short text on the right.
    #tr name satırın kendisi, value sağdaki kısa yazıdır.
    @{ name = $_.Name; value = $_.LastWriteTime.ToString('HH:mm') }
}
# empty is what the tile says when there's nothing to list.
#tr empty, listelenecek bir şey olmayınca kartta yazar.
@{ layout = 'list'; items = @($items); empty = 'No files' } | ConvertTo-Json -Compress -Depth 4
