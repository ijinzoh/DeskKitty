# Runs the released files the way a user would. Used by GitHub Actions, not on a personal PC.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$setup = 'out/DeskKitty-Windows-Setup.exe'
$exe = "$env:LOCALAPPDATA\Programs\DeskKitty\DeskKitty.exe"
if (Test-Path $setup) {
    $p = Start-Process $setup -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES' -PassThru -Wait
    if ($p.ExitCode) { throw "setup exit $($p.ExitCode)" }
} else { $exe = Resolve-Path out/app/DeskKitty.exe }
# With the Dock on, the taskbar must come back however the app ends.
Add-Type -Namespace Check -Name Bar -MemberDefinition '[DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern System.IntPtr FindWindowW(string c, string n); [DllImport("user32.dll")] static extern bool IsWindowVisible(System.IntPtr w); public static bool Shown() { return IsWindowVisible(FindWindowW("Shell_TrayWnd", null)); }'
function Assert-Bar([bool]$shown, [string]$when) {
    for ($i = 0; $i -lt 40 -and [Check.Bar]::Shown() -ne $shown; $i++) { Start-Sleep -Milliseconds 250 }
    if ([Check.Bar]::Shown() -ne $shown) { throw "taskbar shown is not $shown $when" }
    Start-Sleep 1 # The note goes right after the taskbar returns.
    if ($shown -and (Test-Path "$env:LOCALAPPDATA\DeskKitty\taskbar.json")) { throw "the taskbar was not fully restored $when" }
    Write-Host "taskbar shown: $shown $when"
}
function Assert-Folder([bool]$hidden, [string]$when) {
    for ($i = 0; $i -lt 40 -and ((Get-Item $folder -Force).Attributes.HasFlag([IO.FileAttributes]::Hidden)) -ne $hidden; $i++) { Start-Sleep -Milliseconds 250 }
    if ((Get-Item $folder -Force).Attributes.HasFlag([IO.FileAttributes]::Hidden) -ne $hidden) { throw "the folder on the desktop hidden is not $hidden $when" }
    Write-Host "folder on the desktop hidden: $hidden $when"
}
$app = Start-Process $exe -PassThru
Start-Sleep 12
Assert-Bar $false 'right after installing'
if ($app.HasExited) { throw "app exited with $($app.ExitCode)" }
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$image = New-Object System.Drawing.Bitmap $b.Width, $b.Height
$g = [System.Drawing.Graphics]::FromImage($image)
$g.CopyFromScreen(0, 0, 0, 0, $image.Size)
$image.Save((Join-Path (Resolve-Path out) 'installed.png'))
$app.Refresh()
Write-Host "memory $([int]($app.WorkingSet64 / 1MB)) MB, CPU $($app.TotalProcessorTime.TotalSeconds) s"
$data = "$env:LOCALAPPDATA\DeskKitty"
if (Test-Path "$data\error.log") { Get-Content "$data\error.log"; throw 'the app logged an error' }
if (-not (Get-Content "$data\settings.json" -Raw).Contains('"Welcomed": true')) { throw 'settings were not saved' }
$second = Start-Process $exe -PassThru -Wait
if ($second.ExitCode) { throw 'second start failed' }
Start-Sleep 2
if ($app.HasExited) { throw 'second start closed the app' }
if (Test-Path $setup) {
    # Installing again and uninstalling must close the running copy first.
    Start-Process $setup -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES' -Wait
    if (-not $app.WaitForExit(5000)) { throw 'update did not close the app' }
    Assert-Bar $true 'after the first update'
    $settings = Get-Content "$data\settings.json" -Raw | ConvertFrom-Json
    $settings | Add-Member BottomDock $true -Force
    # A folder of the desktop that is in the widget and hidden there.
    $folder = Join-Path ([Environment]::GetFolderPath('Desktop')) 'DeskKitty check'
    New-Item $folder -ItemType Directory -Force | Out-Null
    $settings | Add-Member Folders @(@{ Path = $folder }) -Force
    $settings | Add-Member HideOriginals $true -Force
    $settings | Add-Member AskedOriginals $true -Force
    $settings | ConvertTo-Json -Depth 20 | Set-Content "$data\settings.json"
    $app = Start-Process $exe -PassThru
    Assert-Bar $false 'with the Dock'
    Assert-Folder $true 'with the widget'
    Start-Process $setup -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES' -Wait
    if (-not $app.WaitForExit(5000)) { throw 'update did not close the app with the Dock' }
    Assert-Bar $true 'after an update'
    Assert-Folder $false 'while DeskKitty is closed for an update'
    $app = Start-Process $exe -PassThru
    Assert-Bar $false 'after the update, with the Dock'
    Assert-Folder $true 'after the update'
    Start-Sleep 2
    Stop-Process -Id $app.Id -Force
    Assert-Bar $true 'after a crash'
    $app = Start-Process $exe -PassThru
    Assert-Bar $false 'before uninstalling'
    Start-Sleep 5
    Start-Process "$env:LOCALAPPDATA\Programs\DeskKitty\unins000.exe" -ArgumentList '/VERYSILENT' -Wait
    Start-Sleep 3
    if (-not $app.HasExited) { throw 'uninstall did not close the app' }
    if (Test-Path $exe) { throw 'uninstall left the app' }
    Assert-Bar $true 'after uninstalling'
    Assert-Folder $false 'after uninstalling'
    Remove-Item $folder
    $bin = (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel' -ErrorAction SilentlyContinue).'{645FF040-5081-101B-9F08-00AA002F954E}'
    if ($bin -or (Test-Path "$data\bin.json")) { throw 'the Recycle Bin did not return to the desktop' }
    if (Test-Path "$data\error.log") { Get-Content "$data\error.log"; throw 'the app logged an error' }
} else { Start-Process $exe -ArgumentList '--quit' -Wait; if (-not $app.WaitForExit(5000)) { throw 'did not quit' } }
Write-Host 'PASS install, start, second start, update and uninstall'
