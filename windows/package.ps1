# Builds the portable ZIP and, when Inno Setup is available, the installer.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$version = ([xml](Get-Content Directory.Build.props)).Project.PropertyGroup.Version
Remove-Item out/app, out/DeskKitty-Windows*, out/SHA256SUMS -Recurse -Force -ErrorAction SilentlyContinue
dotnet publish App -c Release -o out/app
if ($LASTEXITCODE) { exit $LASTEXITCODE }
# Everything else that it needs is a part of Windows.
Get-ChildItem out/app -Exclude DeskKitty.exe | Remove-Item -Recurse -Force
if ((Get-Item out/app/DeskKitty.exe).Length -gt 2MB) { throw 'DeskKitty has to stay small' }
Copy-Item ../LICENSE out/app/LICENSE.txt
Copy-Item ../Resources/ARTWORK.md out/app/ARTWORK.txt
Compress-Archive out/app/* out/DeskKitty-Windows.zip
$iscc = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
if (Test-Path $iscc) {
    & $iscc /Qp "/DVersion=$version" Installer.iss
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
} else { Write-Host 'Inno Setup 6 was not found. Only the ZIP was created.' }
Get-ChildItem out/DeskKitty-Windows* | ForEach-Object {
    "$((Get-FileHash $_ -Algorithm SHA256).Hash.ToLower())  $($_.Name)"
} | Set-Content out/SHA256SUMS
Get-ChildItem out/DeskKitty-Windows* | Format-Table Name, Length
Get-Content out/SHA256SUMS
