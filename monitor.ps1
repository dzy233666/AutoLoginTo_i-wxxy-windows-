#requires -Version 5.1
<#
  monitor.ps1 —— 后台监视器（Windows / PowerShell）

  对应 Linux 原版 NetworkManager dispatcher + wxxy-wifi-login.sh 合起来做的事：
  不停地检测"是不是连上了需要认证的校园网"，是且还没通外网就去调 login-wifi.ps1 登录。

  判定信号（不再依赖 SSID，这样有线和无线都能覆盖）：
      认证服务器 10.1.99.100:801 连得上  AND  外网探测失败  =>  需要登录
  只要网线口 / i-wxxy WiFi 都指向同一个 Dr.COM 认证服务器，这套逻辑就通用。

  安装时会把本脚本注册到"启动文件夹"，开机登录后自动在后台跑。
  手动停止：在脚本目录下创建一个名为 .monitor.stop 的文件，或直接结束该 powershell 进程。
#>
[CmdletBinding()]
param([string]$ConfigPath = '')
$ErrorActionPreference = 'Stop'

# 统一输入/输出编码为 UTF-8：保证中文日志与控制台一致、正确解码子进程(引擎)输出
try {
    [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
    $OutputEncoding = New-Object System.Text.UTF8Encoding($false)
} catch {}

function Get-ScriptDir {
    if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
}
$SCRIPT_DIR = Get-ScriptDir
if (-not $ConfigPath) { $ConfigPath = Join-Path $SCRIPT_DIR 'config.json' }

# ---- 单实例锁：避免重复启动两个监视器 ----
$created = $false
$mutex = $null
try {
    $mutex = New-Object System.Threading.Mutex($true, 'wxxy-wifi-monitor', [ref]$created)
} catch { $created = $false }
if (-not $created) {
    Write-Host '另一个 monitor 已在运行，本实例退出。'
    exit 0
}

# ---- 配置读取辅助 ----
function Get-Cfg {
    param($cfg, [string]$Key, $Default)
    if ($null -ne $cfg) {
        $p = $cfg.PSObject.Properties[$Key]
        if ($null -ne $p) { return $p.Value }
    }
    return $Default
}

$cfg = $null
if (Test-Path -LiteralPath $ConfigPath) {
    try { $cfg = Get-Content -LiteralPath $ConfigPath -Raw -Encoding UTF8 | ConvertFrom-Json } catch { $cfg = $null }
}

if ($null -eq $cfg) {
    Write-Host "找不到配置文件：$ConfigPath  请先运行 install.ps1 生成 config.json。"
    exit 1
}

$PortalHost = [string](Get-Cfg $cfg 'portalHost' '10.1.99.100')
$PortalPort = [int](Get-Cfg $cfg 'portalPort' 801)
$AccountId  = [string](Get-Cfg $cfg 'accountId' '')
$Suffix     = [string](Get-Cfg $cfg 'operatorSuffix' '@telecom')
$Probes     = @(Get-Cfg $cfg 'onlineProbes' @('223.5.5.5:443','119.29.29.29:443'))
$PollSec    = [int](Get-Cfg $cfg 'pollSeconds' 6)
if ($PollSec -lt 3) { $PollSec = 3 }
$RetryBase  = [int](Get-Cfg $cfg 'retryBaseSeconds' 5)
$RetryMax   = [int](Get-Cfg $cfg 'retryMaxSeconds' 60)
$VerifyTries = [int](Get-Cfg $cfg 'verifyTries' 3)
$VerifyGap  = [int](Get-Cfg $cfg 'verifyGapSeconds' 3)
$Notify     = [bool](Get-Cfg $cfg 'notify' $true)
$LogFile    = [string](Get-Cfg $cfg 'logFile' '')
if (-not $LogFile) { $LogFile = Join-Path $SCRIPT_DIR 'wxxy-login.log' }
$EnginePath = Join-Path $SCRIPT_DIR 'login-wifi.ps1'
$StopFile   = Join-Path $SCRIPT_DIR '.monitor.stop'

# ---- 密码（与 login-wifi.ps1 同一套规则，供启动前预检）----
function Resolve-Password {
    $plain = Get-Cfg $cfg 'passwordPlain' ''
    if ($plain) { return $plain }
    $blob = Get-Cfg $cfg 'passwordEncrypted' ''
    if ($blob) {
        try {
            $sec = ConvertTo-SecureString $blob
            return (New-Object System.Net.NetworkCredential('', $sec)).Password
        } catch { return '' }
    }
    return ''
}
$PwdProbe = Resolve-Password
if (-not $AccountId -or -not $PwdProbe) {
    Write-Host 'config.json 里缺少学号或密码，无法自动登录。请先运行 install.ps1。'
    exit 1
}

function Write-Log {
    param([string]$Msg)
    $line = '{0} [MONITOR] {1}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $Msg
    Write-Host $line
    try { Add-Content -LiteralPath $LogFile -Value $line -Encoding UTF8 } catch {}
}

# ---- 通知（Windows 气泡），失败静默 ----
Add-Type -AssemblyName System.Windows.Forms | Out-Null
Add-Type -AssemblyName System.Drawing | Out-Null
function Show-Balloon {
    param([string]$Title, [string]$Text, [string]$Kind = 'Info')
    if (-not $Notify) { return }
    try {
        $kindEnum = switch ($Kind) {
            'Warning' { [System.Windows.Forms.ToolTipIcon]::Warning }
            'Error'   { [System.Windows.Forms.ToolTipIcon]::Error }
            default   { [System.Windows.Forms.ToolTipIcon]::Info }
        }
        $tip = New-Object System.Windows.Forms.NotifyIcon
        $tip.Icon = [System.Drawing.SystemIcons]::Information
        $tip.Visible = $true
        $tip.BalloonTipTitle = $Title
        $tip.BalloonTipText = $Text
        $tip.BalloonTipIcon = $kindEnum
        $tip.ShowBalloonTip(4000)
        # 保留图标对象一段时间，让气泡正常展示后再释放
        Start-Sleep -Seconds 3
        try { $tip.Dispose() } catch {}
    } catch {}
}

# ---- TCP 探测：host:port 能否连通 ----
function Test-Tcp {
    param([string]$HostPort, [int]$TimeoutMs = 1500)
    $parts = $HostPort.Split(':')
    if ($parts.Length -ne 2) { return $false }
    $hostName = $parts[0]
    $port = 0
    if (-not [int]::TryParse($parts[1], [ref]$port)) { return $false }
    $client = New-Object System.Net.Sockets.TcpClient
    try {
        $iar = $client.BeginConnect($hostName, $port, $null, $null)
        if (-not $iar.AsyncWaitHandle.WaitOne($TimeoutMs, $false)) { return $false }
        try { $client.EndConnect($iar) } catch { return $false }
        return $client.Connected
    } catch { return $false }
    finally { try { $client.Dispose() } catch {} }
}

# ---- 是否有外网：任一在线探测点能连通即认为有外网 ----
function Test-Online {
    foreach ($p in $Probes) {
        if (Test-Tcp -HostPort $p) { return $true }
    }
    return $false
}

function Get-Now { return [DateTimeOffset]::Now.ToUnixTimeSeconds() }

# ---- 调用登录引擎（子进程），返回解析后的结果对象 ----
function Invoke-LoginEngine {
    $out = & powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "$EnginePath" -ConfigPath "$ConfigPath" -AsJson 2>$null
    $code = $LASTEXITCODE
    $obj = $null
    if ($out) {
        try { $obj = (($out | Out-String) | ConvertFrom-Json) } catch { $obj = $null }
    }
    if ($null -eq $obj) { $obj = @{ status = 'error'; message = "引擎未返回结果(exit=$code)" } }
    $obj | Add-Member -NotePropertyName exitCode -NotePropertyValue $code -Force
    return $obj
}

# ===================== 主循环 =====================
Write-Log ("监视器启动。portal=" + $PortalHost + ":" + $PortalPort + "  学号=" + $AccountId + $Suffix + "  探测点=" + ($Probes -join ',') + "  轮询=" + $PollSec + "s")
Write-Log '提示：手动停止 = 创建文件 .monitor.stop，或结束本 powershell 进程。'

$lastState  = ''
$lastNotify = ''        # ok / fail：只在结果变化时弹一次通知
$failStreak = 0
$lastAttempt = 0

while ($true) {
    try {
        if (Test-Path -LiteralPath $StopFile) {
            try { Remove-Item -LiteralPath $StopFile -Force } catch {}
            Write-Log '检测到 .monitor.stop，监视器退出。'
            break
        }

        $now = Get-Now
        $portalUp = Test-Tcp -HostPort ("$PortalHost`:$PortalPort")
        $state = ''

        if (-not $portalUp) {
            # 不在校园网（连不上认证服务器）——安静等待
            $state = 'Idle'
            if ($state -ne $lastState) {
                Write-Log '状态 -> Idle：不在校园网，等待接入...'
                $lastState = $state
            }
            $failStreak = 0
            $lastAttempt = 0
        } else {
            $online = Test-Online
            if ($online) {
                $state = 'Online'
                if ($state -ne $lastState) {
                    Write-Log '状态 -> Online：外网可用，无需登录。'
                    $lastState = $state
                }
                $failStreak = 0
            } else {
                $state = 'NeedLogin'
                if ($state -ne $lastState) {
                    Write-Log '状态 -> NeedLogin：在校园网但外网不通，尝试登录...'
                    $lastState = $state
                }

                # 冷却控制，避免过度请求服务器
                $cooldown = $RetryBase * [Math]::Pow(2, [Math]::Min($failStreak, 6))
                if ($cooldown -gt $RetryMax) { $cooldown = $RetryMax }
                $cooldown = [int]$cooldown

                if (($now - $lastAttempt) -ge $cooldown) {
                    $lastAttempt = Get-Now
                    Write-Log ('第 ' + ($failStreak + 1) + ' 次尝试登录 ...')
                    $r = Invoke-LoginEngine

                    $status = [string]$r.status
                    $msg    = [string]$r.message
                    Write-Log ("引擎返回 status=" + $status + "  msg=" + $msg)

                    if ($status -eq 'ok' -or $status -eq 'online') {
                        # 服务器已确认：全新登录成功，或该账号本来就已在线
                        $confirmed = ($status -eq 'online')
                        if (-not $confirmed) {
                            # 用外网探测复核几遍，确认真的通了（Dr.COM 生效常有 1~3 秒延迟）
                            for ($i = 1; $i -le $VerifyTries; $i++) {
                                Start-Sleep -Seconds $VerifyGap
                                if (Test-Online) { $confirmed = $true; break }
                            }
                        }
                        if ($confirmed) {
                            Write-Log '登录已确认，校园网就绪。'
                            $failStreak = 0
                            if ($lastNotify -ne 'ok') {
                                Show-Balloon -Title 'i-wxxy 校园网' -Text '登录成功，校园网已就绪！' -Kind 'Information'
                                $lastNotify = 'ok'
                            }
                        } else {
                            $failStreak++
                            Write-Log '引擎报成功但外网仍未通，稍后重试（可能探测点配置需调整）。'
                            if ($lastNotify -ne 'fail') {
                                Show-Balloon -Title 'i-wxxy 校园网' -Text '已发起登录但暂未连通，请稍候或查看日志。' -Kind 'Warning'
                                $lastNotify = 'fail'
                            }
                        }
                    } else {
                        $failStreak++
                        if ($lastNotify -ne 'fail') {
                            Show-Balloon -Title 'i-wxxy 认证异常' -Text "登录失败：$msg  详见日志 $LogFile" -Kind 'Error'
                            $lastNotify = 'fail'
                        }
                    }
                }
            }
        }
    } catch {
        try { Write-Log ('主循环异常：' + $_.Exception.Message) } catch {}
    }

    Start-Sleep -Seconds $PollSec
}

try { $mutex.ReleaseMutex(); $mutex.Dispose() } catch {}
exit 0
