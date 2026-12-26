#requires -Version 5.1
<#
  stop.ps1 —— 停止当前运行中的后台监视器（优雅退出）

  说明：
  - 只停"这一次"，不会删除开机自启，下次登录 Windows 时它还会自动启动。
  - 想永久关闭"开机自启"：运行 uninstall.cmd，或删除注册表
    HKCU\Software\Microsoft\Windows\CurrentVersion\Run 下的 i-wxxy-auto-login
    （见 方案说明.md）。
#>
$ErrorActionPreference = 'Continue'

function Get-ScriptDir {
    if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
}
$DIR = Get-ScriptDir
$StopFile = Join-Path $DIR '.monitor.stop'

function Get-MonitorProcs {
    try {
        return @(Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" -ErrorAction Stop |
                 Where-Object { $_.CommandLine -like '*monitor.ps1*' })
    } catch { return @() }
}

Write-Host '检查是否运行中的后台监视器...'
$clients = @(Get-Process -Name 'WxxyClient' -ErrorAction SilentlyContinue)
foreach ($c in $clients) {
    try {
        Stop-Process -Id $c.Id -Force
        Write-Host ("已停止图形客户端 PID " + $c.Id) -ForegroundColor Green
    } catch {}
}
if ($clients.Count -gt 0) { Write-Host '图形客户端已停止（托盘图标会消失）。' -ForegroundColor Green }

$proc = @(Get-MonitorProcs)
if ($proc.Count -eq 0) {
    Write-Host '当前没有运行中的后台监视器（未启动，或已停止）。' -ForegroundColor Green
    try { if (Test-Path -LiteralPath $StopFile) { Remove-Item -LiteralPath $StopFile -Force; Write-Host '已清理遗留的 .monitor.stop 标记。' } } catch {}
    Write-Host '提示：开机自启仍在，下次登录桌面会自动启动。永久关闭请运行 uninstall.cmd。'
    exit 0
}

Write-Host ('发现运行中的监视器进程 PID：' + (($proc.ProcessId) -join ', '))
Write-Host '写入 .monitor.stop 并等待其优雅退出（最多约 15 秒）...'
try { if (Test-Path -LiteralPath $StopFile) { Remove-Item -LiteralPath $StopFile -Force } } catch {}
try { Set-Content -LiteralPath $StopFile -Value 'stop' -Encoding ASCII } catch {}

$deadline = (Get-Date).AddSeconds(15)
$exited = $false
while ((Get-Date) -lt $deadline) {
    Start-Sleep -Milliseconds 500
    if ((@(Get-MonitorProcs)).Count -eq 0) { $exited = $true; break }
}

if ($exited) {
    Write-Host '监视器已优雅退出。' -ForegroundColor Green
} else {
    Write-Host '15 秒内未正常退出，强制结束进程...' -ForegroundColor Yellow
    foreach ($p in $proc) { try { Stop-Process -Id $p.ProcessId -Force } catch {} }
    Start-Sleep -Seconds 1
    Write-Host '已强制停止。' -ForegroundColor Green
}
try { if (Test-Path -LiteralPath $StopFile) { Remove-Item -LiteralPath $StopFile -Force } } catch {}
Write-Host '提示：开机自启仍在，下次登录桌面会自动启动。永久关闭请运行 uninstall.cmd。'
