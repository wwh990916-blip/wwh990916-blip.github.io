$ErrorActionPreference = "Stop"
$exe = (Resolve-Path ./ci-out/WinMigrate.exe).Path
$profile = Join-Path $env:RUNNER_TEMP "AProfile"
foreach ($id in @("voidtools.Everything","SumatraPDF.SumatraPDF")) {
  winget install --id $id --exact --silent --accept-package-agreements --accept-source-agreements | Out-Host
  Write-Host "A winget $id exit=$LASTEXITCODE"
}
& $exe --make-test-data --profile $profile | Out-Host
$long = Join-Path $profile ("Documents\" + ((1..8 | ForEach-Object { "中文长目录名称测试" }) -join "\") + "\深层文件.txt")
New-Item -ItemType Directory -Force (Split-Path $long) | Out-Null
Set-Content -Encoding utf8 $long "deep旧记录"
Set-Content -Encoding utf8 "$profile\Desktop\特殊 字符 (终版) #1 & +.txt" "special旧记录"
New-Item -ItemType Directory -Force "$profile\AppData\Roaming\Everything","$profile\AppData\Local\SumatraPDF" | Out-Null
Set-Content -Encoding utf8 "$profile\AppData\Roaming\Everything\Everything.ini" "old-config-everything"
Set-Content -Encoding utf8 "$profile\AppData\Local\SumatraPDF\SumatraPDF-settings.txt" "old-config-sumatra"
$appsFile = Join-Path $env:RUNNER_TEMP "old-apps.json"
@(
  @{Name="Everything";Version="1.4.1";Publisher="voidtools";InstallPath="C:\Program Files\Everything";Source="registry"},
  @{Name="SumatraPDF";Version="3.5";Publisher="Kowalczyk";InstallPath="C:\Program Files\SumatraPDF";Source="registry"},
  @{Name="Notepad++";Version="8.6";Publisher="Notepad++ Team";InstallPath="C:\Program Files\Notepad++";Source="registry"},
  @{Name="微信";Version="4.0.0";Publisher="Tencent";InstallPath="C:\Program Files\Tencent\WeChat";Source="registry"},
  @{Name="Microsoft Visual C++ 2015-2022 Redistributable (x64)";Version="14.0";Publisher="Microsoft";InstallPath=$null;Source="registry"},
  @{Name="神秘软件";Version="1.0";Publisher=$null;InstallPath=$null;Source="unknown"}
) | ConvertTo-Json | Set-Content -Encoding utf8 $appsFile
$rels = @(
  "Documents\WeChat Files\wxid_test\Msg\聊天记录.db",
  "Documents\WeChat Files\wxid_test\File\照片.jpg",
  "Desktop\工作文档.docx",
  "Downloads\big.bin",
  "AppData\Local\Google\Chrome\User Data\Default\Bookmarks",
  "AppData\Roaming\Code\User\settings.json",
  "AppData\Roaming\Everything\Everything.ini",
  "AppData\Local\SumatraPDF\SumatraPDF-settings.txt",
  "Desktop\特殊 字符 (终版) #1 & +.txt"
)
$lines = @("HASHES") + ($rels | ForEach-Object { "$_=$((Get-FileHash (Join-Path $profile $_)).Hash)" })
$title = "winmigrate-accept-$env:GITHUB_RUN_ID-$env:GITHUB_RUN_ATTEMPT"
$remotePort = $null; $issue = $null
for ($i=0; $i -lt 90 -and -not $remotePort; $i++) {
  $issue = gh issue list --search $title --json number --jq ".[0].number"
  if ($issue) {
    $body = gh issue view $issue --json body --jq ".body"
    if ($body -match "PORT=(\d+)") { $remotePort = $Matches[1] }
  }
  if (-not $remotePort) { Start-Sleep 5 }
}
if (-not $remotePort) { throw "B bore port not published" }
Write-Host "B bore.pub:$remotePort issue=$issue"
($lines -join "`n") | gh issue comment $issue --body-file - | Out-Host
& $exe --send --host bore.pub --port $remotePort --code 123456 --profile $profile --apps-file $appsFile | Out-Host
$code = $LASTEXITCODE
Write-Host "sender exit=$code"
if ($code -ne 0) { throw "sender failed" }
Write-Host "SENDER ALL PASS"
