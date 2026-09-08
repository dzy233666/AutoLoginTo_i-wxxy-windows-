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

# 1. 移除启动文件夹快捷方式
$startupDir = [Environment]::GetFolderPath('Startup')
$lnkPath = Join-Path $startupDir 'i-wxxy-auto-login.lnk'
if (Test-Path -LiteralPath $lnkPath) {
    Remove-Item -LiteralPath $lnkPath -Force
    Write-Host ("已移除开机自启：" + $lnkPath) -ForegroundColor Green
} else {
    Write-Host '未找到开机自启项（可能本就没有注册）。'
}

# 2. 停止正在运行的后台监视器
try {
    $procs = Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" -ErrorAction Stop |
        Where-Object { $_.CommandLine -like '*monitor.ps1*' }
    foreach ($p in $procs) {
        Stop-Process -Id $p.ProcessId -Force -ErrorAction SilentlyContinue
        Write-Host ("已停止监视器进程 PID " + $p.ProcessId) -ForegroundColor Green
    }
    if (-not $procs) { Write-Host '没有正在运行的监视器进程。' }
} catch {
    Write-Host ('提示：未能自动检测/停止监视器进程：' + $_.Exception.Message)
    Write-Host '也可手动创建文件 .monitor.stop 让它优雅退出。'
}

# 3. 可选删除配置与日志
Write-Host ''
$ans = Read-Host '是否同时删除 config.json 与日志文件？[y/N]'
if ($ans -in @('y','Y','yes','YES')) {
    foreach ($f in @('config.json', 'wxxy-login.log')) {
        $p = Join-Path $DIR $f
        if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Force; Write-Host ("已删除 " + $p) }
    }
} else {
    Write-Host '已保留 config.json 与日志文件。'
}

Write-Host ''
Write-Host '卸载完成。脚本文件本身可保留或手动删除。' -ForegroundColor Green
