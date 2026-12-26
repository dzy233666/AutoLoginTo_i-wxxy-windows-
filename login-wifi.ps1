#requires -Version 5.1
<#
  login-wifi.ps1 —— 校园网 Dr.COM 自动认证引擎（Windows / PowerShell）

  对应 Linux 原版 login-wifi-service.sh。核心逻辑一样：
  向 http://10.1.99.100:801/eportal/portal/login 发送一个 GET 请求即完成认证。

  真正的认证实现放在 wxxy-core.ps1，本脚本只负责参数合并与输出；
  monitor.ps1 也引用同一个核心文件，但它在自己的进程内直接调用，不再启动子进程。

  用法：
    手动登录测试    powershell -NoProfile -ExecutionPolicy Bypass -File login-wifi.ps1
    供 monitor 调用  powershell -NoProfile -ExecutionPolicy Bypass -File login-wifi.ps1 -AsJson

  参数可走命令行，缺省读取本脚本同目录下的 config.json。
  退出码: 0=成功/已在线  1=登录失败/出错  2=不在校园网(连不上认证服务器)
#>
[CmdletBinding()]
param(
    [string]$AccountId,          # 学号
    [string]$OperatorSuffix,     # 电信 '@telecom' / 移动 '@cmcc' / 联通 '@unicom' / 校内 ''
    [string]$Password,           # 校园网密码
    [string]$PortalHost,         # 认证服务器 IP
    [int]   $PortalPort = 0,     # 认证服务器端口；0 表示读配置（默认 801）
    [string]$ConfigPath = '',    # 配置文件；缺省取脚本同目录 config.json
    [switch]$AsJson              # 仅向 stdout 输出一行 JSON（供 monitor.ps1 解析）
)
$ErrorActionPreference = 'Stop'

# 统一 stdout / 管道为 UTF-8，避免中文在子进程/控制台间乱码
try { [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false) } catch {}

function Get-ScriptDir {
    if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
}
$SCRIPT_DIR = Get-ScriptDir
if (-not $ConfigPath) { $ConfigPath = Join-Path $SCRIPT_DIR 'config.json' }

# ---- 认证核心函数库 ----
. (Join-Path $SCRIPT_DIR 'wxxy-core.ps1')

$cfg = $null
if (Test-Path -LiteralPath $ConfigPath) {
    try { $cfg = Get-Content -LiteralPath $ConfigPath -Raw -Encoding UTF8 | ConvertFrom-Json } catch { $cfg = $null }
}

# ---- 合并：命令行参数优先，否则读配置文件，否则用内置默认值 ----
if (-not $PortalHost) { $PortalHost = [string](Get-WxxyCfg $cfg 'portalHost' '10.1.99.100') }
if ($PortalPort -le 0) { $PortalPort = [int](Get-WxxyCfg $cfg 'portalPort' 801) }
if (-not $AccountId) { $AccountId = [string](Get-WxxyCfg $cfg 'accountId' '') }
if (-not $OperatorSuffix) { $OperatorSuffix = [string](Get-WxxyCfg $cfg 'operatorSuffix' '@telecom') }
if (-not $Password) { $Password = Resolve-WxxyPassword $cfg }

$LogFile = [string](Get-WxxyCfg $cfg 'logFile' '')
if (-not $LogFile) { $LogFile = Join-Path $SCRIPT_DIR 'wxxy-login.log' }

# ===================== 主流程 =====================
if (-not $AsJson) { Write-Host "正在登录（认证服务器 $PortalHost`:$PortalPort）..." }

$final = Invoke-WxxyLogin -Cfg $cfg -AccountId $AccountId -OperatorSuffix $OperatorSuffix `
                          -Password $Password -PortalHost $PortalHost -PortalPort $PortalPort -LogFile $LogFile

# ---- 输出 ----
if ($AsJson) {
    Write-Output ($final | ConvertTo-Json -Compress)
} else {
    Write-Host ('登录结果：' + $final.status + '  -  ' + $final.message)
    if ($final.sourceIp) { Write-Host ('本机源 IP：' + $final.sourceIp) }
    if ($final.sample)   { Write-Host ('服务器响应(前200字)：' + $final.sample) }
    Write-Host ('日志：' + $LogFile)
}

switch ($final.status) {
    'ok'     { exit 0 }
    'online' { exit 0 }
    'unreachable' { exit 2 }
    default  { exit 1 }
}
