# Developer tool (Debug builds only, see Directory.Build.targets): one call for the Dev inbox of a Debug build.
# Writes PluginsData\Shiftline\dev-request.txt, starts SimHub, waits for dev-result.txt (and for SimHub to end),
# then prints the result, the Dev inbox lines of the SimHub log and how many files were written.
#
#   powershell -NoProfile -File plugin\Shiftline\Dev\dev-export.ps1 [-Folder <path>] [-NoQuit] [-Crash page,browser,start] [-TimeoutSeconds 240]
#
# The pictures go to <notes folder>\screenshots: $env:SHIFTLINE_NOTES, else ..\shiftline-dev next to the repository
# folder when it exists, else .dev in the repository folder (as tools\dev.ps1).
#
# Stops when SimHub is already running: that is the maintainer's SimHub, it is left alone.
param(
    [string]$Folder = '',
    [switch]$NoQuit,
    [string]$Crash = '',            # 'page,browser,start': ends these WebView2 processes first (see DevInbox.cs)
    [int]$TimeoutSeconds = 240
)

$ErrorActionPreference = 'Stop'
if (-not $Folder) {
    $root = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $PSScriptRoot))
    $notes = $env:SHIFTLINE_NOTES
    if (-not $notes) {
        $notes = Join-Path (Split-Path -Parent $root) 'shiftline-dev'
        if (-not (Test-Path $notes)) { $notes = Join-Path $root '.dev' }
    }
    $Folder = Join-Path $notes 'screenshots'
}
$simhub = 'C:\Program Files (x86)\SimHub'
$request = Join-Path $simhub 'PluginsData\Shiftline\dev-request.txt'
$result = Join-Path $Folder 'dev-result.txt'
$log = Join-Path $simhub 'Logs\SimHub.txt'

if (Get-Process -Name SimHubWPF -ErrorAction SilentlyContinue) {
    Write-Output 'SimHub is already running. Close it first; this script only starts and ends its own SimHub.'
    exit 2
}

$dll = Get-Item (Join-Path $simhub 'Shiftline.Plugin.dll')
Write-Output ('Plugin DLL built ' + $dll.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss'))

if (Test-Path $result) { Remove-Item $result }
$lines = @('gallery ' + $Folder)
foreach ($what in ($Crash -split ',' | Where-Object { $_ })) { $lines += 'crash ' + $what }
if (-not $NoQuit) { $lines += 'quit' }
[IO.File]::WriteAllLines($request, $lines)

$started = Get-Date
Start-Process -FilePath (Join-Path $simhub 'SimHubWPF.exe') -WorkingDirectory $simhub | Out-Null

# SimHub restarts itself elevated, so the started process id is of no use: wait for the result file, then for no SimHub.
$deadline = $started.AddSeconds($TimeoutSeconds)
$state = 'timeout'
while ((Get-Date) -lt $deadline) {
    Start-Sleep -Seconds 3
    if (Test-Path $result) {
        if ($NoQuit) { $state = 'result'; break }
        if (-not (Get-Process -Name SimHubWPF -ErrorAction SilentlyContinue)) { $state = 'ended'; break }
    }
}

$seconds = [int]((Get-Date) - $started).TotalSeconds
Write-Output ("Waited $seconds s, state: $state")
if (Test-Path $result) {
    Write-Output '--- dev-result.txt'
    Get-Content $result
} else {
    Write-Output 'No dev-result.txt. Is the installed DLL a Debug build with the Dev inbox?'
}

$since = $started.ToString('yyyy-MM-dd HH:mm:ss')
Write-Output '--- SimHub log (Shiftline lines since start)'
if (Test-Path $log) {
    Get-Content $log | Where-Object {
        $_ -match '^\[(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)' -and $Matches[1] -ge $since -and ($_ -match 'Shiftline' -or $_ -match 'ERROR - Process exiting')
    } | ForEach-Object { if ($_.Length -gt 220) { $_.Substring(0, 220) } else { $_ } }
}

$pictures = @(Get-ChildItem $Folder -Filter *.png -ErrorAction SilentlyContinue | Where-Object { $_.LastWriteTime -ge $started }).Count
$messages = @(Get-ChildItem (Join-Path $Folder 'messages') -Filter *.json -ErrorAction SilentlyContinue | Where-Object { $_.LastWriteTime -ge $started }).Count
Write-Output "--- new files: $pictures pictures, $messages messages"
if (Test-Path $request) { Write-Output 'Warning: dev-request.txt is still there (the plugin did not read it).' }

if ($state -eq 'timeout') { exit 1 }
if ((Test-Path $result) -and ((Get-Content $result -TotalCount 1) -ne 'done')) { exit 1 }
exit 0
