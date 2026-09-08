#requires -Version 5.1
<#
  login-wifi.ps1 —— 校园网 Dr.COM 自动认证引擎（Windows / PowerShell）

  对应 Linux 原版 login-wifi-service.sh。核心逻辑一样：
  向 http://10.1.99.100:801/eportal/portal/login 发送一个 GET 请求即完成认证。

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
    [int]   $PortalPort = 801,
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

# ---- 配置文件读取辅助：键不存在时返回默认值，避免空对象取值报错 ----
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

# ---- 合并：命令行参数优先，否则读配置文件，否则用内置默认值 ----
if (-not $PortalHost) { $PortalHost = Get-Cfg $cfg 'portalHost' '10.1.99.100' }
if (-not $PSBoundParameters.ContainsKey('PortalPort')) { $PortalPort = [int](Get-Cfg $cfg 'portalPort' 801) }
if (-not $AccountId) { $AccountId = Get-Cfg $cfg 'accountId' '' }
if (-not $OperatorSuffix) { $OperatorSuffix = Get-Cfg $cfg 'operatorSuffix' '@telecom' }

$LogFile = Get-Cfg $cfg 'logFile' ''
if (-not $LogFile) { $LogFile = Join-Path $SCRIPT_DIR 'wxxy-login.log' }

# 密码解析：命令行 > 明文配置 > DPAPI 加密配置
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
if (-not $Password) { $Password = Resolve-Password }

function Write-LogFile {
    param([string]$Msg)
    $line = '{0} [LOGIN] {1}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $Msg
    try { Add-Content -LiteralPath $LogFile -Value $line -Encoding UTF8 } catch {}
}
function Write-HostSafe {
    param([string]$Msg)
    if (-not $AsJson) { Write-Host $Msg }
}

# ---- 探测认证服务器并返回本机用于访问它的源 IP（失败返回 $null）----
function Get-TcpSourceIp {
    param([string]$TargetHost, [int]$Port, [int]$TimeoutMs = 2000)
    $client = New-Object System.Net.Sockets.TcpClient
    try {
        $iar = $client.BeginConnect($TargetHost, $Port, $null, $null)
        if (-not $iar.AsyncWaitHandle.WaitOne($TimeoutMs, $false)) { return $null }
        try { $client.EndConnect($iar) } catch { return $null }
        if (-not $client.Connected) { return $null }
        $lep = $client.Client.LocalEndPoint
        if ($lep -is [System.Net.IPEndPoint]) {
            $ip = $lep.Address
            if ($ip.AddressFamily -eq [System.Net.Sockets.AddressFamily]::InterNetwork) { return $ip.ToString() }
        }
        return $null
    } catch { return $null }
    finally { try { $client.Dispose() } catch {} }
}

# ---- 发送登录请求，返回 @{Status;Body} ----
# 使用系统自带的 HttpWebRequest，避免 System.Net.Http 程序集加载问题。
function Send-Login {
    param([string]$Url)
    $req = [System.Net.HttpWebRequest]::Create($Url)
    $req.Method = 'GET'
    $req.Timeout = 8000
    $req.ReadWriteTimeout = 8000
    $req.UserAgent = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36'
    try { $req.Proxy = $null } catch {}   # 绕过系统代理，直连认证服务器
    try { $req.AllowAutoRedirect = $true } catch {}
    try {
        $resp = $req.GetResponse()
    } catch [System.Net.WebException] {
        # 服务器即使报错也会返回响应体，尽量读出来供诊断
        $er = $_.Exception
        if ($er.Response) {
            $resp = $er.Response
        } else {
            throw $_.Exception
        }
    }
    $status = [int]$resp.StatusCode
    $sr = New-Object System.IO.StreamReader($resp.GetResponseStream())
    $body = $sr.ReadToEnd()
    $sr.Dispose()
    $resp.Close()
    return @{ Status = $status; Body = $body }
}

# ---- 判断服务器响应属于哪种结果 ----
# 与 Linux 原版思路一致（原版认为不含 fail 即成功），再补充常见中文提示。
function Classify-Response {
    param([string]$Body)
    if ($Body -match 'fail|wrong|invalid|错误|密码错误|账号或密码|不存在|未开通|欠费|到期|余额不足|限制') { return 'fail' }
    if ($Body -match '在线|重复|already') { return 'online' }   # 服务器告知：该账号已在线
    return 'ok'
}

# ===================== 主流程 =====================
$final = @{ status = 'error'; message = ''; sourceIp = ''; http = 0; sample = '' }
try {
    if (-not $AccountId) {
        throw '缺少学号(accountId)：请先运行 install.ps1，或检查 config.json / 用 -AccountId 传入。'
    }
    if (-not $Password) {
        throw '缺少密码：请先运行 install.ps1，或检查 config.json / 用 -Password 传入。'
    }

    Write-HostSafe "正在探测认证服务器 $PortalHost`:$PortalPort ..."
    $src = Get-TcpSourceIp -TargetHost $PortalHost -Port $PortalPort
    if (-not $src) {
        $final.status = 'unreachable'
        $final.message = "无法连接认证服务器 $PortalHost`:$PortalPort（当前可能不在校园网内，或地址未就绪）。"
        Write-LogFile $final.message
    } else {
        $final.sourceIp = $src

        # 拼接登录 URL，结构逐字段对应原版 README 第 30 行；只把 IP 换成探测到的源 IP
        $encAcc = [uri]::EscapeDataString(",0,$($AccountId)$($OperatorSuffix)")
        $encPwd = [uri]::EscapeDataString($Password)
        $ts = [DateTimeOffset]::Now.ToUnixTimeSeconds()
        $url = "http://$($PortalHost):$($PortalPort)/eportal/portal/login?callback=dr1003&login_method=1&user_account=$encAcc&user_password=$encPwd&wlan_user_ip=$src&wlan_user_ipv6=&wlan_user_mac=000000000000&wlan_ac_ip=&wlan_ac_name=&jsVersion=4.1.3&terminal_type=1&lang=zh-cn&v=$ts&lang=zh"

        Write-HostSafe "以 $src 发起登录请求 ..."
        $r = Send-Login -Url $url
        $final.http = $r.Status
        $sample = $r.Body
        if ($sample.Length -gt 200) { $sample = $sample.Substring(0, 200) }
        $final.sample = $sample

        $kind = Classify-Response -Body $r.Body
        switch ($kind) {
            'ok'     { $final.status = 'ok';     $final.message = '登录成功。' }
            'online' { $final.status = 'online'; $final.message = '服务器提示该账号已在线（视为成功）。' }
            default  { $final.status = 'fail';   $final.message = '登录被拒绝，请核对账号/密码/运营商，详见响应内容。' }
        }
        Write-LogFile ("status=" + $final.status + "  ip=" + $src + "  http=" + $r.Status + "  msg=" + $final.message)
    }
} catch {
    $final.message = '执行出错：' + $_.Exception.Message
    try { Write-LogFile ("status=error  msg=" + $final.message) } catch {}
}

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
