param(
    [Parameter(Mandatory)][ValidateSet('now', 'playpause', 'next', 'previous', 'open')][string]$Do,
    [string]$Link = ''
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object Text.UTF8Encoding $false

function Stop-WithError([string]$Message) { [Console]::Error.WriteLine($Message); exit 1 }

if ($Do -eq 'open') {
    $Link = $Link.Trim()
    if (-not $Link) { $uri = 'spotify:collection:tracks' }
    # -cmatch, because -match trips over the letter I on a Turkish Windows.
    elseif ($Link -cmatch '^(?:https://open\.spotify\.com/(?:intl-[a-z-]+/)?|spotify:)(playlist|album|artist|track|show|episode)[/:]([A-Za-z0-9]+)(?:\?.*)?$') {
        $uri = "spotify:$($Matches[1]):$($Matches[2])"
    }
    else { Stop-WithError 'This is not a Spotify link. In Spotify, use Share, then Copy link.' }
    try { Start-Process $uri } catch { Stop-WithError 'Spotify is not installed.' }
    exit 0
}

# Windows keeps a list of the apps that are playing media. Its methods are asynchronous
# and Windows PowerShell can't await them, so this turns them into a .NET task and waits.
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$asTask = [WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
    $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'
} | Select-Object -First 1
function Wait-For($Operation, [Type]$Type) {
    $task = $asTask.MakeGenericMethod($Type).Invoke($null, @($Operation))
    if (-not $task.Wait(4000)) { throw 'Windows did not answer in time.' }
    $task.Result
}

$managerType = [Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager, Windows.Media.Control, ContentType = WindowsRuntime]
$songType = [Windows.Media.Control.GlobalSystemMediaTransportControlsSessionMediaProperties, Windows.Media.Control, ContentType = WindowsRuntime]
$manager = Wait-For ($managerType::RequestAsync()) $managerType
$spotify = $manager.GetSessions() | Where-Object { $_.SourceAppUserModelId -like '*spotify*' } | Select-Object -First 1

if ($Do -eq 'now') {
    if (-not $spotify) { '{"value":"Spotify","sub":"Not playing"}'; exit 0 }
    $song = Wait-For ($spotify.TryGetMediaPropertiesAsync()) $songType
    $playing = "$($spotify.GetPlaybackInfo().PlaybackStatus)" -eq 'Playing'
    $tile = @{ value = $song.Title; sub = $song.Artist }
    if (-not $song.Title) { $tile.value = 'Spotify' }
    if ($playing) { $tile.color = '#1ED760' }
    $tile | ConvertTo-Json -Compress
    exit 0
}

if (-not $spotify) {
    if ($Do -ne 'playpause') { Stop-WithError 'Spotify is not playing anything.' }
    try { Start-Process 'spotify:' } catch { Stop-WithError 'Spotify is not installed.' }
    exit 0
}
$operation = switch ($Do) {
    'playpause' { $spotify.TryTogglePlayPauseAsync() }
    'next' { $spotify.TrySkipNextAsync() }
    'previous' { $spotify.TrySkipPreviousAsync() }
}
if (-not (Wait-For $operation ([bool]))) { Stop-WithError 'Spotify did not accept the command.' }
