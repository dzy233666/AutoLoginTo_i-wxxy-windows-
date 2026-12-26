#requires -Version 5.1
<#
  monitor.ps1 —— 后台监视器（Windows / PowerShell）

  对应 Linux 原版 NetworkManager dispatcher + wxxy-wifi-login.sh 合起来做的事：
  不停地检测"是不是连上了需要认证的校园网"，是且还没通外网就去登录。

  判定信号（不依赖 SSID，这样有线和无线都能覆盖）：
      认证服务器 10.1.99.100:801 连得上  AND  外网探测失败  =>  需要登录

  速度优化（相比旧版）：
    * 认证服务器与外网探测都改用并发 TCP 连接，单次判定最长 1 秒左右（旧版串行最多 4.5 秒）
    * 未接入 / 待登录时用 1 秒快速轮询，正常在线时保持 6 秒，减少无效等待
    * 已在线时按本机实际流量决定是否探测外网：空闲不盲查，最长按配置兜底一次
    * 登录引擎在监视器进程内直接执行，不再每次新建 powershell 子进程
    * 登录成功后立即连续复核外网（旧版先死等 3 秒），通常 1 秒内确认
    * 睡眠/休眠唤醒后按墙钟立即重新检测；网卡地址变化也会立即触发检测
    * 通知图标延迟到第一次需要弹窗时才加载，缩短开机启动耗时

  安装时会把本脚本注册到"当前用户登录时自动运行"（注册表 Run 项）。
  手动停止：在脚本目录下创建一个名为 .monitor.stop 的文件，或直接结束该 powershell 进程。
#>
[CmdletBinding()]
param([string]$ConfigPath = '')
$ErrorActionPreference = 'Stop'

# 统一输入/输出编码为 UTF-8：保证中文日志与控制台一致、正确解码子进程输出
try {
    [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
    $OutputEncoding = New-Object System.Text.UTF8Encoding($false)
} catch {}

function Get-ScriptDir {
    if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
}
$SCRIPT_DIR = Get-ScriptDir
if (-not $ConfigPath) { $ConfigPath = Join-Path $SCRIPT_DIR 'config.json' }

# 新的图形客户端在运行时，不再启动旧的 PowerShell 监视器，避免双重登录。
$guiRunning = @(Get-Process -Name 'WxxyClient' -ErrorAction SilentlyContinue)
if ($guiRunning.Count -gt 0) {
    Write-Host '图形客户端 WxxyClient.exe 正在运行，本 PowerShell 监视器不启动。'
    exit 0
}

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

# ---- 认证核心函数库（进程内调用，省去子进程开销）----
. (Join-Path $SCRIPT_DIR 'wxxy-core.ps1')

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
$Ssid       = [string](Get-Cfg $cfg 'ssid' '')

# 轮询节奏：在线时慢、待接入/待登录时快
$PollSec        = [int](Get-Cfg $cfg 'pollSeconds' 6)
if ($PollSec -lt 3) { $PollSec = 3 }
$FastPollSec    = [int](Get-Cfg $cfg 'fastPollSeconds' 1)
if ($FastPollSec -lt 1) { $FastPollSec = 1 }
$RetryMax       = [int](Get-Cfg $cfg 'retryMaxSeconds' 60)
$RetryBase      = [int](Get-Cfg $cfg 'retryBaseSeconds' 5)

# 在线时的"心跳"策略：默认不盲查，只有检测到本机流量或到达兜底时间才真正探测外网
$TrafficKbThreshold = [int](Get-Cfg $cfg 'trafficKbThreshold' 32)
if ($TrafficKbThreshold -lt 0) { $TrafficKbThreshold = 0 }
$OnlineProbeMaxSec  = [int](Get-Cfg $cfg 'onlineProbeMaxSeconds' 60)
if ($OnlineProbeMaxSec -lt 10) { $OnlineProbeMaxSec = 10 }
$PostLoginBoostSec  = [int](Get-Cfg $cfg 'postLoginBoostSeconds' 120)
if ($PostLoginBoostSec -lt 0) { $PostLoginBoostSec = 0 }

# 探测/复核超时：并发执行，取值只影响"最坏情况"
$PortalTimeoutMs   = [int](Get-Cfg $cfg 'portalTimeoutMs' 600)
if ($PortalTimeoutMs -lt 200) { $PortalTimeoutMs = 200 }
if ($PortalTimeoutMs -gt 5000) { $PortalTimeoutMs = 5000 }
$ProbeTimeoutMs    = [int](Get-Cfg $cfg 'probeTimeoutMs' 800)
if ($ProbeTimeoutMs -lt 300) { $ProbeTimeoutMs = 300 }
if ($ProbeTimeoutMs -gt 5000) { $ProbeTimeoutMs = 5000 }
$VerifyTimeoutSec  = [int](Get-Cfg $cfg 'verifyTimeoutSeconds' 8)
if ($VerifyTimeoutSec -lt 2) { $VerifyTimeoutSec = 2 }
$VerifyIntervalMs  = 350
$AutoWifi          = [bool](Get-Cfg $cfg 'autoConnectWifi' $true)

$Notify     = [bool](Get-Cfg $cfg 'notify' $true)
$LogFile    = [string](Get-Cfg $cfg 'logFile' '')
if (-not $LogFile) { $LogFile = Join-Path $SCRIPT_DIR 'wxxy-login.log' }
$StopFile   = Join-Path $SCRIPT_DIR '.monitor.stop'

function Write-Log {
    param([string]$Msg)
    $line = '{0} [MONITOR] {1}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $Msg
    Write-Host $line
    try { Add-Content -LiteralPath $LogFile -Value $line -Encoding UTF8 } catch {}
}

# ---- 密码预检（与登录引擎同一套规则）----
# 计划任务可能在登录瞬间就启动，比用户配置单元稍早；这里给 DPAPI 最多 10 秒加载时间。
$PwdProbe = Resolve-WxxyPassword $cfg
if (-not $PwdProbe -and $AccountId) {
    $pwdDeadline = (Get-Date).AddSeconds(10)
    while ((Get-Date) -lt $pwdDeadline -and -not $PwdProbe) {
        Start-Sleep -Milliseconds 500
        $PwdProbe = Resolve-WxxyPassword $cfg
    }
    if ($PwdProbe) { Write-Log '启动较早，等待用户配置加载后已成功解密密码。' }
}
if (-not $AccountId -or -not $PwdProbe) {
    Write-Log 'config.json 里缺少学号或密码，无法自动登录。请先运行 install.ps1。'
    exit 1
}

# ---- 通知（Windows 气泡），失败静默 ----
# 延迟加载 WinForms/Drawing：开机启动时不必为一次通知先加载两个程序集，能少几百毫秒。
# 气泡显示完几秒后自动回收托盘图标，避免长期占用托盘。
$script:NotifyIcon = $null
$script:NotifyIconUntil = [DateTime]::MinValue
function Show-Balloon {
    param([string]$Title, [string]$Text, [string]$Kind = 'Info')
    if (-not $Notify) { return }
    try {
        if ($null -eq $script:NotifyIcon) {
            Add-Type -AssemblyName System.Windows.Forms | Out-Null
            Add-Type -AssemblyName System.Drawing | Out-Null
            $icon = New-Object System.Windows.Forms.NotifyIcon
            $icon.Icon = [System.Drawing.SystemIcons]::Information
            $icon.Visible = $true
            $script:NotifyIcon = $icon
        }
        $kindEnum = switch ($Kind) {
            'Warning' { [System.Windows.Forms.ToolTipIcon]::Warning }
            'Error'   { [System.Windows.Forms.ToolTipIcon]::Error }
            default   { [System.Windows.Forms.ToolTipIcon]::Info }
        }
        $script:NotifyIcon.BalloonTipTitle = $Title
        $script:NotifyIcon.BalloonTipText = $Text
        $script:NotifyIcon.BalloonTipIcon = $kindEnum
        # 不再像旧版那样睡 3 秒等气泡，避免拖慢后续检测
        $script:NotifyIcon.ShowBalloonTip(4000)
        $script:NotifyIconUntil = (Get-Date).AddSeconds(10)
    } catch {}
}

function Clear-NotifyIcon {
    if ($null -eq $script:NotifyIcon) { return }
    if ((Get-Date) -lt $script:NotifyIconUntil) { return }
    try { $script:NotifyIcon.Dispose() } catch {}
    $script:NotifyIcon = $null
}

function Get-Now { return [DateTimeOffset]::Now.ToUnixTimeSeconds() }

# ---- 外网是否可用：任一探测点能连通即算 ----
function Test-Online {
    param([int]$TimeoutMs = 0)
    if ($TimeoutMs -le 0) { $TimeoutMs = $ProbeTimeoutMs }
    # 任一探测点连通即返回，在线时通常几十毫秒出结果
    return (Test-WxxyTcpAny -Targets $Probes -TimeoutMs $TimeoutMs)
}

# ---- 登录后快速复核：每 350ms 探测一次，直到通或超时 ----
function Wait-Online {
    param([int]$TimeoutSec = 0)
    if ($TimeoutSec -le 0) { $TimeoutSec = $VerifyTimeoutSec }
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    $probeTimeout = [Math]::Min($ProbeTimeoutMs, 800)
    while ($true) {
        if (Test-Online -TimeoutMs $probeTimeout) { return $true }
        $remain = ($deadline - (Get-Date)).TotalMilliseconds
        if ($remain -le 0) { return $false }
        Start-Sleep -Milliseconds ([int][Math]::Min($VerifyIntervalMs, [Math]::Max(100, $remain)))
    }
}

# ---- 本机累计收发字节数：用来判断"这台电脑现在有没有在用网络" ----
# 接口列表缓存 60 秒（重新枚举约 70ms，而读取计数器只要 2ms）。
$script:NetIfaces = @()
$script:NetIfacesAt = [DateTime]::MinValue
function Get-NetByteCount {
    $now = Get-Date
    if ($script:NetIfaces.Count -eq 0 -or ($now - $script:NetIfacesAt).TotalSeconds -ge 60) {
        try {
            $script:NetIfaces = @([System.Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces() |
                Where-Object {
                    $_.OperationalStatus -eq [System.Net.NetworkInformation.OperationalStatus]::Up -and
                    $_.NetworkInterfaceType -ne [System.Net.NetworkInformation.NetworkInterfaceType]::Loopback
                })
        } catch { $script:NetIfaces = @() }
        $script:NetIfacesAt = $now
    }
    $sum = [double]0
    foreach ($ni in $script:NetIfaces) {
        try {
            $s4 = $ni.GetIPStatistics()
            $sum += [double]$s4.BytesReceived + [double]$s4.BytesSent
        } catch {}
        try {
            $s6 = $ni.GetIPv6Statistics()
            $sum += [double]$s6.BytesReceived + [double]$s6.BytesSent
        } catch {}
    }
    return $sum
}

# ---- 等待下一轮；被"网卡地址变化"或"从睡眠唤醒"打断时立刻返回 ----
$script:NetEventIds = @()
try {
    Register-ObjectEvent -InputObject ([System.Net.NetworkInformation.NetworkChange]) -EventName NetworkAddressChanged -SourceIdentifier 'wxxy-net-addr' | Out-Null
    Register-ObjectEvent -InputObject ([System.Net.NetworkInformation.NetworkChange]) -EventName NetworkAvailabilityChanged -SourceIdentifier 'wxxy-net-avail' | Out-Null
    $script:NetEventIds = @('wxxy-net-addr', 'wxxy-net-avail')
} catch { $script:NetEventIds = @() }

function Wait-NextCheck {
    param([int]$Seconds)
    if ($Seconds -lt 1) { $Seconds = 1 }
    $end = (Get-Date).AddSeconds($Seconds)
    while ($true) {
        $remain = ($end - (Get-Date)).TotalMilliseconds
        if ($remain -le 0) { return }
        Start-Sleep -Milliseconds ([int][Math]::Min(250, [Math]::Max(50, $remain)))
        if ($script:NetEventIds.Count -gt 0) {
            foreach ($id in $script:NetEventIds) {
                $evs = @(Get-Event -SourceIdentifier $id -ErrorAction Ignore)
                if ($evs.Count -gt 0) {
                    foreach ($e in $evs) {
                        try { Remove-Event -EventIdentifier $e.EventIdentifier -ErrorAction Ignore } catch {}
                    }
                    return
                }
            }
        }
    }
}

# ---- 无线网卡断开时主动请求连接（可选，只有配置了 ssid 且确实断开才动作）----
$script:LastWifiTry = 0
function Connect-WxxyWifi {
    param([string]$Name)
    if (-not $Name) { return }
    $nowTs = Get-Now
    if (($nowTs - $script:LastWifiTry) -lt 30) { return }
    $script:LastWifiTry = $nowTs
    try {
        $text = (& netsh wlan show interfaces 2>$null | Out-String)
        if (-not $text -or $text -notmatch '(?im)^\s*(State|状态)\s*:') { return }   # 没有无线网卡
        $m = [regex]::Match($text, '(?im)^\s*(State|状态)\s*:\s*([^\r\n]+)')
        if (-not $m.Success) { return }
        $state = $m.Groups[2].Value.Trim()
        # 只在"确实断开"时尝试；已连接（无论哪个 SSID）都不打扰
        if ($state -notmatch '(?i)^(disconnected|已断开连接|断开连接|断开)$') { return }
        $profiles = (& netsh wlan show profiles 2>$null | Out-String)
        if (-not $profiles -or $profiles.IndexOf($Name, [StringComparison]::OrdinalIgnoreCase) -lt 0) { return }
        & netsh wlan connect name="$Name" 2>$null | Out-Null
        Write-Log "无线网卡处于断开状态，已请求连接 WiFi：$Name"
    } catch {}
}

# ===================== 主循环 =====================
$upText = ''
try {
    $msUp = [Environment]::TickCount
    if ($msUp -lt 0) { $msUp = $msUp + 4294967296 }   # 32 位计数溢出（开机超过 24.9 天）
    $upText = '  开机已 ' + [int]([TimeSpan]::FromMilliseconds($msUp).TotalMinutes) + ' 分钟'
} catch {}
Write-Log ("监视器启动(v2)。portal=" + $PortalHost + ":" + $PortalPort + "  学号=" + $AccountId + $Suffix + "  探测点=" + ($Probes -join ',') + "  轮询=" + $PollSec + "s(在线)/" + $FastPollSec + "s(待接入)  在线心跳=流量感知(阈值" + $TrafficKbThreshold + "KB，兜底" + $OnlineProbeMaxSec + "s)" + $upText)
Write-Log '提示：手动停止 = 创建文件 .monitor.stop，或结束本 powershell 进程。'

$lastState  = ''
$lastNotify = ''        # ok / fail：只在结果变化时弹一次通知
$failStreak = 0
$lastAttempt = 0
$firstCheck = $true
$lastBytes = Get-NetByteCount      # 上一次采样到的累计字节数
$nextFullProbe = Get-Date          # 首次必定做完整探测
$boostUntil = [DateTime]::MinValue # 登录成功后的一段时间内保持高频探测

while ($true) {
    $interval = $PollSec
    try {
        if (Test-Path -LiteralPath $StopFile) {
            try { Remove-Item -LiteralPath $StopFile -Force } catch {}
            Write-Log '检测到 .monitor.stop，监视器退出。'
            break
        }

        Clear-NotifyIcon

        $checkStarted = Get-Date
        $now = Get-Now

        # 0) 本地流量采样：用"这台电脑现在有没有在收发数据"来决定要不要真正探测外网
        $bytesNow = Get-NetByteCount
        $trafficKb = 0
        if ($lastBytes -ge 0 -and $bytesNow -ge $lastBytes) {
            $trafficKb = [Math]::Round(($bytesNow - $lastBytes) / 1KB, 1)
        }
        $lastBytes = $bytesNow

        $wasOnline = ($lastState -eq 'Online')
        $boosting  = ((Get-Date) -lt $boostUntil)
        $needProbe = (-not $wasOnline) -or $boosting -or
                     ($trafficKb -ge $TrafficKbThreshold) -or
                     ((Get-Date) -ge $nextFullProbe)

        $portalUp = $false
        $online = $false
        if ($wasOnline -and -not $needProbe) {
            # 已在线且本机几乎没流量：跳过网络探测（空闲时不再每 6 秒查一次）
            $portalUp = $true
            $online = $true
        } else {
            $nextFullProbe = (Get-Date).AddSeconds($OnlineProbeMaxSec)
            if ($wasOnline) {
                # 已在线时先只探测外网（一次）；失败再查认证服务器，
                # 用来区分"被 Dr.COM 踢下线"和"已经离开校园网"
                $online = Test-Online
                if ($online) {
                    $portalUp = $true
                } else {
                    $portalRes = Test-WxxyTcpMany -Targets @("$PortalHost`:$PortalPort") -TimeoutMs $PortalTimeoutMs
                    $portalUp = [bool]$portalRes["$PortalHost`:$PortalPort"]
                }
            } else {
                $portalRes = Test-WxxyTcpMany -Targets @("$PortalHost`:$PortalPort") -TimeoutMs $PortalTimeoutMs
                $portalUp = [bool]$portalRes["$PortalHost`:$PortalPort"]
                if ($portalUp) { $online = Test-Online }
            }
        }

        if ($firstCheck) {
            $firstCheck = $false
            try {
                $ms = [int]((Get-Date) - $checkStarted).TotalMilliseconds
                $st = if ($online) { 'Online' } elseif ($portalUp) { 'NeedLogin' } else { 'Idle' }
                Write-Log ("首次检测完成，用时 " + $ms + " ms，当前状态 " + $st + "。")
            } catch {}
        }

        if (-not $portalUp) {
            # 不在校园网（连不上认证服务器）——安静等待，但保持 1 秒级快速探测
            $state = 'Idle'
            if ($state -ne $lastState) {
                Write-Log '状态 -> Idle：不在校园网，等待接入...'
                $lastState = $state
            }
            $failStreak = 0
            $lastAttempt = 0
            $interval = $FastPollSec
            if ($AutoWifi) { Connect-WxxyWifi -Name $Ssid }
        } elseif ($online) {
            $state = 'Online'
            if ($state -ne $lastState) {
                Write-Log '状态 -> Online：外网可用，无需登录。'
                $lastState = $state
            }
            $failStreak = 0
            $interval = $PollSec
        } else {
            $state = 'NeedLogin'
            if ($state -ne $lastState) {
                Write-Log '状态 -> NeedLogin：在校园网但外网不通，尝试登录...'
                $lastState = $state
            }

            # 冷却控制：失败后 5→10→20…→60 秒退避，避免过度请求服务器
            $cooldown = $RetryBase * [Math]::Pow(2, [Math]::Min($failStreak, 6))
            if ($cooldown -gt $RetryMax) { $cooldown = $RetryMax }
            $cooldown = [int]$cooldown

            if (($now - $lastAttempt) -ge $cooldown) {
                $lastAttempt = Get-Now
                Write-Log ('第 ' + ($failStreak + 1) + ' 次尝试登录 ...')

                # 进程内直接登录：不再启动 powershell 子进程、不再重复探测认证服务器
                $r = Invoke-WxxyLogin -Cfg $cfg -AccountId $AccountId -OperatorSuffix $Suffix `
                                      -PortalHost $PortalHost -PortalPort $PortalPort -LogFile $LogFile

                $status = [string]$r.status
                $msg    = [string]$r.message
                Write-Log ("引擎返回 status=" + $status + "  msg=" + $msg)

                if ($status -eq 'ok' -or $status -eq 'online') {
                    if ($status -eq 'online') {
                        # 服务器已确认账号在线，无需再等外网
                        $confirmed = $true
                    } else {
                        # 立即连续复核（而不是旧版先睡 3 秒），Dr.COM 一般 1 秒内生效
                        $confirmed = Wait-Online
                    }
                    if ($confirmed) {
                        $cost = [Math]::Round(((Get-Date) - $checkStarted).TotalSeconds, 1)
                        Write-Log ("登录已确认，校园网就绪（本次检测→确认耗时 " + $cost + " 秒）。")
                        $failStreak = 0
                        # 刚登录的一段时间内容易被 Dr.COM 再次踢下线，保持高频探测
                        $boostUntil = (Get-Date).AddSeconds($PostLoginBoostSec)
                        $nextFullProbe = (Get-Date).AddSeconds($OnlineProbeMaxSec)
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
                $interval = $FastPollSec
            } else {
                # 冷却期内不必频繁探测；最多每 15 秒确认一次状态，
                # 被网卡变化/唤醒打断会提前重查
                $remain = $cooldown - ($now - $lastAttempt)
                if ($remain -lt 1) { $remain = 1 }
                if ($remain -gt 15) { $remain = 15 }
                $interval = [int]$remain
            }
        }
    } catch {
        try { Write-Log ('主循环异常：' + $_.Exception.Message) } catch {}
        $interval = $FastPollSec
    }

    Wait-NextCheck -Seconds $interval
}

foreach ($id in $script:NetEventIds) {
    try { Unregister-Event -SourceIdentifier $id -ErrorAction SilentlyContinue } catch {}
}
try { if ($script:NotifyIcon) { $script:NotifyIcon.Dispose() } } catch {}
try { $mutex.ReleaseMutex(); $mutex.Dispose() } catch {}
exit 0
