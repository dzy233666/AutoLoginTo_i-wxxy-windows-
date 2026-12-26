#requires -Version 5.1
<#
  wxxy-core.ps1 —— 认证与网络探测核心函数库（只定义函数，不产生副作用）

  被两个脚本共同引用：
    * login-wifi.ps1：手动登录 / 旧版 monitor 以子进程方式调用
    * monitor.ps1   ：在自身进程内直接调用，省去每次登录都新建 powershell 子进程、
                      以及重复探测认证服务器的开销（开机首次登录可快 1~2 秒）

  所有函数都不依赖脚本所在目录，调用方负责传入配置对象与日志路径。
#>

# ---- 配置读取辅助：键不存在时返回默认值，避免空对象取值报错 ----
function Get-WxxyCfg {
    param($cfg, [string]$Key, $Default)
    if ($null -ne $cfg) {
        $p = $cfg.PSObject.Properties[$Key]
        if ($null -ne $p) { return $p.Value }
    }
    return $Default
}

# 密码解析：明文配置优先，其次 DPAPI 加密串
function Resolve-WxxyPassword {
    param($cfg)
    $plain = Get-WxxyCfg $cfg 'passwordPlain' ''
    if ($plain) { return [string]$plain }
    $blob = Get-WxxyCfg $cfg 'passwordEncrypted' ''
    if ($blob) {
        try {
            $sec = ConvertTo-SecureString ([string]$blob)
            return (New-Object System.Net.NetworkCredential('', $sec)).Password
        } catch { return '' }
    }
    return ''
}

# ---- 探测目标并返回本机用于访问它的源 IP（失败返回 $null）----
function Get-WxxyTcpSourceIp {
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

# ---- 并发 TCP 探测：一次把多个 host:port 同时发起，共用一个总超时 ----
# 返回 hashtable：key = 原始 "host:port"，value = $true / $false
# 相比逐个串行探测，未认证时最长等待从 "N × 超时" 降到 "1 × 超时"。
function Test-WxxyTcpMany {
    param([string[]]$Targets, [int]$TimeoutMs = 1200)

    $results = @{}
    if ($TimeoutMs -lt 100) { $TimeoutMs = 100 }
    $pending = New-Object System.Collections.ArrayList

    foreach ($t in @($Targets)) {
        if ([string]::IsNullOrWhiteSpace($t)) { continue }
        if ($results.ContainsKey($t)) { continue }
        $results[$t] = $false

        $parts = $t.Split(':')
        $port = 0
        if ($parts.Length -ne 2 -or -not [int]::TryParse($parts[1], [ref]$port)) { continue }

        $client = $null
        try {
            $client = New-Object System.Net.Sockets.TcpClient
            $iar = $client.BeginConnect($parts[0], $port, $null, $null)
            [void]$pending.Add([pscustomobject]@{ Target = $t; Client = $client; Iar = $iar })
        } catch {
            try { if ($client) { $client.Dispose() } } catch {}
        }
    }

    $deadline = [DateTime]::UtcNow.AddMilliseconds($TimeoutMs)
    foreach ($item in $pending) {
        try {
            $remain = [int]([Math]::Max(0, ($deadline - [DateTime]::UtcNow).TotalMilliseconds))
            if ($item.Iar.AsyncWaitHandle.WaitOne($remain, $false)) {
                try {
                    $item.Client.EndConnect($item.Iar)
                    if ($item.Client.Connected) { $results[$item.Target] = $true }
                } catch {}
            }
        } catch {
        } finally {
            try { $item.Client.Dispose() } catch {}
        }
    }

    return $results
}

# ---- 并发探测多个目标，任意一个连通就立即返回 $true ----
# 用于"外网是否可用"：在线时最先成功的那个通常几十毫秒就返回，
# 不必像 Test-WxxyTcpMany 那样等到所有失败目标都超时。
function Test-WxxyTcpAny {
    param([string[]]$Targets, [int]$TimeoutMs = 1200)

    if ($TimeoutMs -lt 100) { $TimeoutMs = 100 }
    $pending = New-Object System.Collections.ArrayList
    $clients = New-Object System.Collections.ArrayList

    foreach ($t in @($Targets)) {
        if ([string]::IsNullOrWhiteSpace($t)) { continue }
        $parts = $t.Split(':')
        $port = 0
        if ($parts.Length -ne 2 -or -not [int]::TryParse($parts[1], [ref]$port)) { continue }
        $client = $null
        try {
            $client = New-Object System.Net.Sockets.TcpClient
            $iar = $client.BeginConnect($parts[0], $port, $null, $null)
            [void]$pending.Add([pscustomobject]@{ Client = $client; Iar = $iar })
            [void]$clients.Add($client)
        } catch {
            try { if ($client) { $client.Dispose() } } catch {}
        }
    }

    $connected = $false
    try {
        $deadline = [DateTime]::UtcNow.AddMilliseconds($TimeoutMs)
        while ($pending.Count -gt 0) {
            $remain = [int](($deadline - [DateTime]::UtcNow).TotalMilliseconds)
            if ($remain -le 0) { break }
            $handles = @()
            foreach ($it in $pending) { $handles += $it.Iar.AsyncWaitHandle }
            $idx = [System.Threading.WaitHandle]::WaitAny($handles, [Math]::Min($remain, 200))
            if ($idx -lt 0) { continue }   # 本次等待超时（可能是 200ms 切片），继续等

            $item = $pending[$idx]
            $pending.RemoveAt($idx)
            try {
                $item.Client.EndConnect($item.Iar)
                if ($item.Client.Connected) { $connected = $true; break }
            } catch {}
        }
    } catch {
    } finally {
        foreach ($c in $clients) { try { $c.Dispose() } catch {} }
    }
    return $connected
}

# 单个目标探测（兼容旧调用）
function Test-WxxyTcp {
    param([string]$Target, [int]$TimeoutMs = 1200)
    $r = Test-WxxyTcpMany -Targets @($Target) -TimeoutMs $TimeoutMs
    return [bool]$r[$Target]
}

# ---- 发送登录请求，返回 @{Status;Body} ----
# 使用系统自带的 HttpWebRequest，避免 System.Net.Http 程序集加载问题。
function Send-WxxyLoginRequest {
    param([string]$Url, [int]$TimeoutMs = 8000)
    $req = [System.Net.HttpWebRequest]::Create($Url)
    $req.Method = 'GET'
    $req.Timeout = $TimeoutMs
    $req.ReadWriteTimeout = $TimeoutMs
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
function Get-WxxyLoginKind {
    param([string]$Body)
    if ($Body -match 'fail|wrong|invalid|错误|密码错误|账号或密码|不存在|未开通|欠费|到期|余额不足|限制') { return 'fail' }
    if ($Body -match '在线|重复|already') { return 'online' }   # 服务器告知：该账号已在线
    return 'ok'
}

function Write-WxxyLog {
    param([string]$LogFile, [string]$Tag, [string]$Message)
    if (-not $LogFile) { return }
    $line = '{0} [{1}] {2}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $Tag, $Message
    try { Add-Content -LiteralPath $LogFile -Value $line -Encoding UTF8 } catch {}
}

# ---- 完整登录流程：探测源 IP → 发请求 → 判定结果 ----
# 返回 hashtable：status / message / sourceIp / http / sample
#   status: ok | online | fail | unreachable | error
function Invoke-WxxyLogin {
    param(
        $Cfg,
        [string]$AccountId,
        [string]$OperatorSuffix,
        [string]$Password,
        [string]$PortalHost,
        [int]$PortalPort = 0,
        [string]$LogFile = ''
    )

    $final = @{ status = 'error'; message = ''; sourceIp = ''; http = 0; sample = '' }

    try {
        if (-not $AccountId)     { $AccountId = [string](Get-WxxyCfg $Cfg 'accountId' '') }
        if (-not $OperatorSuffix) { $OperatorSuffix = [string](Get-WxxyCfg $Cfg 'operatorSuffix' '@telecom') }
        if (-not $PortalHost)    { $PortalHost = [string](Get-WxxyCfg $Cfg 'portalHost' '10.1.99.100') }
        if ($PortalPort -le 0)   { $PortalPort = [int](Get-WxxyCfg $Cfg 'portalPort' 801) }
        if (-not $LogFile)       { $LogFile = [string](Get-WxxyCfg $Cfg 'logFile' '') }
        if (-not $Password)      { $Password = Resolve-WxxyPassword $Cfg }

        if (-not $AccountId) {
            throw '缺少学号(accountId)：请先运行 install.ps1，或检查 config.json / 用 -AccountId 传入。'
        }
        if (-not $Password) {
            throw '缺少密码：请先运行 install.ps1，或检查 config.json / 用 -Password 传入。'
        }

        $src = Get-WxxyTcpSourceIp -TargetHost $PortalHost -Port $PortalPort
        if (-not $src) {
            $final.status = 'unreachable'
            $final.message = "无法连接认证服务器 $PortalHost`:$PortalPort（当前可能不在校园网内，或地址未就绪）。"
            Write-WxxyLog -LogFile $LogFile -Tag 'LOGIN' -Message $final.message
            return $final
        }
        $final.sourceIp = $src

        # 拼接登录 URL，结构逐字段对应原版 README；只把 IP 换成探测到的源 IP
        $encAcc = [uri]::EscapeDataString(",0,$($AccountId)$($OperatorSuffix)")
        $encPwd = [uri]::EscapeDataString($Password)
        $ts = [DateTimeOffset]::Now.ToUnixTimeSeconds()
        $url = "http://$($PortalHost):$($PortalPort)/eportal/portal/login?callback=dr1003&login_method=1&user_account=$encAcc&user_password=$encPwd&wlan_user_ip=$src&wlan_user_ipv6=&wlan_user_mac=000000000000&wlan_ac_ip=&wlan_ac_name=&jsVersion=4.1.3&terminal_type=1&lang=zh-cn&v=$ts&lang=zh"

        $r = Send-WxxyLoginRequest -Url $url
        $final.http = $r.Status
        $sample = $r.Body
        if ($sample.Length -gt 200) { $sample = $sample.Substring(0, 200) }
        $final.sample = $sample

        $kind = Get-WxxyLoginKind -Body $r.Body
        switch ($kind) {
            'ok'     { $final.status = 'ok';     $final.message = '登录成功。' }
            'online' { $final.status = 'online'; $final.message = '服务器提示该账号已在线（视为成功）。' }
            default  { $final.status = 'fail';   $final.message = '登录被拒绝，请核对账号/密码/运营商，详见响应内容。' }
        }
        Write-WxxyLog -LogFile $LogFile -Tag 'LOGIN' -Message ("status=" + $final.status + "  ip=" + $src + "  http=" + $r.Status + "  msg=" + $final.message)
    } catch {
        $final.message = '执行出错：' + $_.Exception.Message
        if (-not $LogFile) { $LogFile = [string](Get-WxxyCfg $Cfg 'logFile' '') }
        Write-WxxyLog -LogFile $LogFile -Tag 'LOGIN' -Message ("status=error  msg=" + $final.message)
    }

    return $final
}
