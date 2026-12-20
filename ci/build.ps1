$ErrorActionPreference = "Stop"
dotnet publish src/WinMigrate.App -c Release -r win-x64 --self-contained false -o ci-out --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "build failed" }
Write-Host "BUILD OK: $((Get-Item ci-out/WinMigrate.exe).Length) bytes"
& ./ci-out/WinMigrate.exe --scan-apps | Out-File -Encoding utf8 scan-apps.json
$apps = Get-Content scan-apps.json -Raw | ConvertFrom-Json
Write-Host "SCAN-APPS real registry count=$($apps.Count)"
$apps | Select-Object -First 5 Name, Version | Format-Table | Out-String | Write-Host
if ($apps.Count -lt 5) { throw "registry scan too few" }
