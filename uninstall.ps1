#requires -Version 5.1
<#
  uninstall.ps1 —— 卸载：移除开机自启、可选停止监视器、可选删除配置/日志
#>
$ErrorActionPreference = 'Continue'

function Get-ScriptDir {
    if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
}
$DIR = Get-ScriptDir

Write-Host '卸载校园网自动登录' -ForegroundColor Cyan

# 1. 移除开机自启（注册表 Run 项 + 旧版启动文件夹快捷方式）
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$runName = 'i-wxxy-auto-login'
try {
    $v = Get-ItemProperty -Path $runKey -Name $runName -ErrorAction SilentlyContinue
    if ($null -ne $v) {
        Remove-ItemProperty -Path $runKey -Name $runName -Force
        Write-Host '已移除开机自启：注册表 Run 项 i-wxxy-auto-login' -ForegroundColor Green
    } else {
        Write-Host '未找到开机自启 Run 项（可能本就没有注册）。'
    }
} catch {
    Write-Host ('移除 Run 项失败：' + $_.Exception.Message)
}

$startupDir = [Environment]::GetFolderPath('Startup')
$lnkPath = Join-Path $startupDir 'i-wxxy-auto-login.lnk'
if (Test-Path -LiteralPath $lnkPath) {
    Remove-Item -LiteralPath $lnkPath -Force
    Write-Host ("已移除旧版启动文件夹快捷方式：" + $lnkPath) -ForegroundColor Green
}

# 1.5 移除"登录时立即启动"的计划任务（需要管理员权限）
$taskName = 'i-wxxy-auto-login'
try {
    $task = Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
    if ($task) {
        Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction Stop
        Write-Host '已移除登录计划任务 i-wxxy-auto-login' -ForegroundColor Green
    } else {
        Write-Host '未找到登录计划任务（可能本就没有注册）。'
    }
} catch {
    Write-Host ('移除计划任务失败（需要管理员权限）：' + $_.Exception.Message) -ForegroundColor Yellow
    Write-Host '请右键"以管理员身份运行" uninstall.cmd，或在任务计划程序中手动删除 i-wxxy-auto-login。'
}

# 2. 停止正在运行的客户端 / 监视器
$clients = @(Get-Process -Name 'WxxyClient' -ErrorAction SilentlyContinue)
foreach ($c in $clients) {
    try {
        Stop-Process -Id $c.Id -Force
        Write-Host ("已停止图形客户端 PID " + $c.Id) -ForegroundColor Green
    } catch {}
}
try {
    $procs = Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" -ErrorAction Stop |
        Where-Object { $_.CommandLine -like '*monitor.ps1*' }
    foreach ($p in $procs) {
        Stop-Process -Id $p.ProcessId -Force -ErrorAction SilentlyContinue
        Write-Host ("已停止监视器进程 PID " + $p.ProcessId) -ForegroundColor Green
    }
    if (-not $procs -and $clients.Count -eq 0) { Write-Host '没有正在运行的客户端/监视器进程。' }
} catch {
    Write-Host ('提示：未能自动检测/停止监视器进程：' + $_.Exception.Message)
    Write-Host '也可手动创建文件 .monitor.stop 让它优雅退出。'
}

# 3. 可选删除配置与日志
Write-Host ''
$ans = Read-Host '是否同时删除 config.json 与日志文件？[y/N]'
if ($ans -in @('y','Y','yes','YES')) {
    foreach ($f in @('config.json', 'wxxy-login.log', 'wxxy-login.log.1', 'wxxy-setup.log')) {
        $p = Join-Path $DIR $f
        if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Force; Write-Host ("已删除 " + $p) }
    }
} else {
    Write-Host '已保留 config.json 与日志文件。'
}

Write-Host ''
Write-Host '卸载完成。脚本文件本身可保留或手动删除。' -ForegroundColor Green
