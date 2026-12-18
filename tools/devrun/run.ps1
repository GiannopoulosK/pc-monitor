# Elevated dev runner, started by scheduled task PcMonitorDev. Runs job.ps1 once, logs to job.log.
$d = $PSScriptRoot
$job = Join-Path $d 'job.ps1'
$log = Join-Path $d 'job.log'
if (-not (Test-Path $job)) { "no job" | Out-File $log -Encoding utf8; exit }
$run = Join-Path $d 'job.running.ps1'
Move-Item $job $run -Force
try { & $run *>&1 | Out-File $log -Encoding utf8 -Width 400; $c = $LASTEXITCODE } catch { $_ | Out-File $log -Append -Encoding utf8; $c = 1 }
"EXIT $c" | Add-Content $log -Encoding utf8
