$ErrorActionPreference = "Stop"
$exe = (Resolve-Path ./ci-out/WinMigrate.exe).Path
$profile = Join-Path $env:RUNNER_TEMP "BProfile"
New-Item -ItemType Directory -Force "$profile\Desktop" | Out-Null
Set-Content -Encoding utf8 "$profile\Desktop\工作文档.docx" "B机原有内容-冲突备份测试"
Write-Host "B profile=$profile (pure new machine, only conflict file pre-placed)"
$recv = Start-Process $exe -ArgumentList "--receive","--code","123456","--profile",$profile,"--port","48621","--install-apps" -RedirectStandardOutput recv.log -RedirectStandardError recv.err -PassThru -NoNewWindow
Write-Host "receiver pid=$($recv.Id)"
$boreUrl = "https://" + "github.com/ekzhang/bore/releases/download/v0.5.3/bore-v0.5.3-x86_64-pc-windows-msvc.zip"
Invoke-WebRequest $boreUrl -OutFile bore.zip
Expand-Archive bore.zip -DestinationPath bore -Force
$bore = Start-Process ./bore/bore.exe -ArgumentList "local","48621","--to","bore.pub" -RedirectStandardOutput bore.log -RedirectStandardError bore.err -PassThru -NoNewWindow
$remotePort = $null
for ($i=0; $i -lt 60 -and -not $remotePort; $i++) {
  Start-Sleep 2
  $txt = (Get-Content bore.log,bore.err -Raw -ErrorAction SilentlyContinue)
  if ($txt -match "bore\.pub:(\d+)") { $remotePort = $Matches[1] }
}
if (-not $remotePort) { Get-Content bore.log,bore.err -ErrorAction SilentlyContinue; throw "bore port not found" }
Write-Host "BORE PORT=$remotePort"
$title = "winmigrate-accept-$env:GITHUB_RUN_ID-$env:GITHUB_RUN_ATTEMPT"
gh issue create --title $title --body "PORT=$remotePort" | Out-Host
$deadline = (Get-Date).AddMinutes(25)
while (-not $recv.HasExited -and (Get-Date) -lt $deadline) { Start-Sleep 5; $recv.Refresh() }
if (-not $recv.HasExited) { Stop-Process -Id $recv.Id -Force; throw "receiver timeout" }
Write-Host "=== receiver log ==="; Get-Content recv.log -ErrorAction SilentlyContinue | Out-Host
Get-Content recv.err -ErrorAction SilentlyContinue | Out-Host
Write-Host "receiver exit=$($recv.ExitCode)"
if ($recv.ExitCode -ne 0) { throw "receiver failed" }
$hashBody = $null
for ($i=0; $i -lt 30 -and -not $hashBody; $i++) {
  $issue = gh issue list --search $title --json number --jq ".[0].number"
  if ($issue) {
    $comments = gh issue view $issue --json comments --jq ".comments[].body"
    foreach ($c in $comments) { if ($c -match "HASHES") { $hashBody = $c } }
  }
  if (-not $hashBody) { Start-Sleep 5 }
}
if (-not $hashBody) { throw "A hashes not published" }
$fail = 0
foreach ($line in ($hashBody -split "`n")) {
  if ($line -match "^(.+)=([0-9A-Fa-f]{64})$") {
    $rel = $Matches[1].Trim(); $want = $Matches[2].ToUpper()
    $p = Join-Path $profile $rel
    if (-not (Test-Path $p)) { Write-Host "FAIL missing $rel"; $fail++; continue }
    $got = (Get-FileHash $p).Hash.ToUpper()
    if ($got -eq $want) { Write-Host "PASS hash $rel" } else { Write-Host "FAIL hash $rel"; $fail++ }
  }
}
foreach ($rel in @("Documents\空文件.txt","Documents\空目录","Desktop\工作文档.docx")) {
  if (Test-Path (Join-Path $profile $rel)) { Write-Host "PASS exists $rel" } else { Write-Host "FAIL exists $rel"; $fail++ }
}
$baks = Get-ChildItem "$profile\Desktop" -Filter "*.bak-*" -ErrorAction SilentlyContinue
if ($baks) { Write-Host "PASS conflict backup $($baks[0].Name)" } else { Write-Host "FAIL conflict backup"; $fail++ }
if (Test-Path "$profile\winmigrate-pending.json") { Write-Host "PENDING: $(Get-Content "$profile\winmigrate-pending.json" -Raw)" }
$appsAfter = & $exe --scan-apps | ConvertFrom-Json
foreach ($n in @("Everything","SumatraPDF","Notepad++")) {
  $hit = $appsAfter | Where-Object { $_.Name -like "*$n*" }
  Write-Host "APP-CHECK $n : $(if ($hit) { 'installed' } else { 'NOT installed' })"
}
if ($fail -gt 0) { throw "verify failed $fail" }
Write-Host "RECEIVER ALL PASS"
