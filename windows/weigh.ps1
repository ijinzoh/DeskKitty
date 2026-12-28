# Measures what the released app costs while nobody uses it. Used by GitHub Actions, not on a personal PC.
# These machines have no graphics card, so the processor does more than on a usual PC.
param([string]$Exe = 'out/app/DeskKitty.exe', [int]$Seconds = 20, [string]$Only = '*')
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$Exe = Resolve-Path $Exe
$data = "$env:LOCALAPPDATA\DeskKitty"
$cores = [Environment]::ProcessorCount
function Measure-App([string]$name, [hashtable]$settings) {
    if ($name -notlike $Only) { return }
    New-Item $data -ItemType Directory -Force | Out-Null
    (@{ Welcomed = $true } + $settings) | ConvertTo-Json | Set-Content "$data\settings.json"
    $clock = [Diagnostics.Stopwatch]::StartNew()
    Start-Process $Exe | Out-Null
    Start-Sleep 12
    $all = @(Get-Process DeskKitty)
    $started = ($all | ForEach-Object { $_.TotalProcessorTime.TotalSeconds } | Measure-Object -Sum).Sum
    $clock.Restart()
    Start-Sleep $Seconds
    $all | ForEach-Object { $_.Refresh() }
    $used = ($all | ForEach-Object { $_.TotalProcessorTime.TotalSeconds } | Measure-Object -Sum).Sum - $started
    $own = (Get-CimInstance Win32_PerfFormattedData_PerfProc_Process -Filter "Name like 'DeskKitty%'" | Measure-Object WorkingSetPrivate -Sum).Sum
    $private = ($all | Measure-Object PrivateMemorySize64 -Sum).Sum
    Write-Host ("WEIGHT {0}: processor {1:0.00}% of the PC ({2:0.0}% of one of {3} cores), memory {4:0} MB (reserved {5:0} MB), start {6:0.0} s of processor, {7} processes" -f `
        $name, (100 * $used / $clock.Elapsed.TotalSeconds / $cores), (100 * $used / $clock.Elapsed.TotalSeconds), $cores, ($own / 1MB), ($private / 1MB), $started, $all.Count)
    Start-Process $Exe -ArgumentList '--quit' -Wait
    Start-Sleep 2
}
$none = @{ Clock = $false; Weather = $false; Calendar = $false; Todo = $false; Monitor = $false; Focus = $false; Shelf = $false; Dock = $false }
Measure-App 'nothing on' $none
Measure-App 'clock only' ($none + @{} | ForEach-Object { $c = $_.Clone(); $c.Clock = $true; $c })
Measure-App 'as installed' @{}
Measure-App 'with the Dock' @{ BottomDock = $true }
Measure-App 'only the Dock' ($none + @{ BottomDock = $true })
