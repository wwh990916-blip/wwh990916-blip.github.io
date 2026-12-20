$ErrorActionPreference = "Stop"
$exe = (Resolve-Path ./ci-out/WinMigrate.exe).Path
$fail = 0
function Check($name, $cond) { if ($cond) { Write-Host "PASS $name" } else { Write-Host "FAIL $name"; $script:fail++ } }

# core tests on real Windows
$env:TMPDIR = "D:\wmtest"; New-Item -ItemType Directory -Force $env:TMPDIR | Out-Null
dotnet run --project tests/WinMigrate.Tests -c Release | Out-Host
Check "core-tests-exit0" ($LASTEXITCODE -eq 0)

# GUI smoke: starts and stays alive with a window
$gui = Start-Process $exe -PassThru
Start-Sleep 6
$gui.Refresh()
Check "gui-alive" (-not $gui.HasExited)
Write-Host "gui title=$($gui.MainWindowTitle)"
if (-not $gui.HasExited) { Stop-Process -Id $gui.Id -Force }

# loopback dual-profile: disconnect mid-transfer, reconnect, resume
$aProfile = Join-Path $env:RUNNER_TEMP "BAProfile"
$bProfile = Join-Path $env:RUNNER_TEMP "BBProfile"
& $exe --make-test-data --profile $aProfile | Out-Host
# 60MB file so transfer takes a while
$big = Join-Path $aProfile "Downloads\huge.bin"
$fs = [IO.File]::Create($big); $buf = New-Object byte[] 1048576
for ($i=0; $i -lt 60; $i++) { $fs.Write($buf,0,$buf.Length) }; $fs.Close()
$wantHash = (Get-FileHash $big).Hash

function Run-Pair($killAfterSec) {
  $recv = Start-Process $exe -ArgumentList "--receive","--code","123456","--profile",$bProfile,"--port","48631" -RedirectStandardOutput b-recv.log -RedirectStandardError b-recv.err -PassThru -NoNewWindow
  Start-Sleep 2
  $send = Start-Process $exe -ArgumentList "--send","--host","127.0.0.1","--port","48631","--code","123456","--profile",$aProfile -RedirectStandardOutput b-send.log -RedirectStandardError b-send.err -PassThru -NoNewWindow
  if ($killAfterSec -gt 0) {
    Start-Sleep $killAfterSec
    if (-not $recv.HasExited) { Stop-Process -Id $recv.Id -Force; Write-Host "killed receiver mid-transfer (disconnect test)" }
    $send.WaitForExit(30000) | Out-Null
    if (-not $send.HasExited) { Stop-Process -Id $send.Id -Force }
    Write-Host "sender after disconnect exit=$($send.ExitCode)"
    return $false
  }
  $send.WaitForExit(300000) | Out-Null; $recv.WaitForExit(60000) | Out-Null
  Write-Host "pair sender exit=$($send.ExitCode) receiver exit=$($recv.ExitCode)"
  Get-Content b-recv.log -Tail 5 -ErrorAction SilentlyContinue | Out-Host
  return ($send.ExitCode -eq 0 -and $recv.ExitCode -eq 0)
}

Run-Pair 3 | Out-Null
$part = Get-ChildItem $bProfile -Recurse -Filter "*.winmigrate-part" -ErrorAction SilentlyContinue
Write-Host "part files after disconnect: $($part.Count) $(if($part){$part[0].Length})"
$ok2 = Run-Pair 0
Check "reconnect-resume-complete" $ok2
$gotBig = Join-Path $bProfile "Downloads\huge.bin"
Check "huge-hash-intact" ((Test-Path $gotBig) -and (Get-FileHash $gotBig).Hash -eq $wantHash)
$wx = Join-Path $bProfile "Documents\WeChat Files\wxid_test\Msg\聊天记录.db"
Check "wechat-record-intact" ((Test-Path $wx) -and (Get-FileHash $wx).Hash -eq (Get-FileHash (Join-Path $aProfile "Documents\WeChat Files\wxid_test\Msg\聊天记录.db")).Hash)
# duplicate run: everything skipped, still exit 0
$ok3 = Run-Pair 0
Check "duplicate-run-ok" $ok3
$recvLog = Get-Content b-recv.log -Raw
Write-Host "last receiver log tail:"; Get-Content b-recv.log -Tail 3 | Out-Host

if ($fail -gt 0) { throw "boundary failed $fail" }
Write-Host "BOUNDARY ALL PASS"
