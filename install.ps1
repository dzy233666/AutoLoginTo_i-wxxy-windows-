#requires -Version 5.1
<#
  install.ps1 —— 一键安装配置（Windows / PowerShell）

  做什么：
    1. 交互式填写 运营商 / 学号 / 密码，生成 config.json
    2. 密码默认用 Windows DPAPI 加密后存储（只在本机、本用户下可解密）
    3. 可选立即测试登录一次
    4. 把后台监视器注册到"启动文件夹"，开机登录后自动运行

  运行方式：在资源管理器里双击 install.cmd，或在终端里执行
      powershell -NoProfile -ExecutionPolicy Bypass -File install.ps1
#>
$ErrorActionPreference = 'Stop'

function Get-ScriptDir {
    if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
}
$DIR = Get-ScriptDir
$ConfigPath = Join-Path $DIR 'config.json'

function SecureToPlain {
    param($secure)
    if ($null -eq $secure) { return '' }
    return (New-Object System.Net.NetworkCredential('', $secure)).Password
}

Write-Host '==============================================' -ForegroundColor Cyan
Write-Host '  校园网(i-wxxy) Windows 自动登录 - 安装配置' -ForegroundColor Cyan
Write-Host '==============================================' -ForegroundColor Cyan
Write-Host ''

# ---- 1. 运营商 ----
$operators = @(
    @{ Name = '无锡学院(校内)';    Suffix = '' },
    @{ Name = '中国移动(学号@cmcc)';   Suffix = '@cmcc' },
    @{ Name = '中国联通(学号@unicom)'; Suffix = '@unicom' },
    @{ Name = '中国电信(学号@telecom)'; Suffix = '@telecom' }
)
Write-Host '请选择运营商：' -ForegroundColor Yellow
for ($i = 0; $i -lt $operators.Count; $i++) {
    Write-Host ("   {0}. {1}" -f ($i + 1), $operators[$i].Name)
}
$sel = Read-Host '请输入编号 [默认 4: 电信]'
if ([string]::IsNullOrWhiteSpace($sel)) { $sel = '4' }
$idx = [int]$sel - 1
if ($idx -lt 0 -or $idx -ge $operators.Count) {
    Write-Host '运营商编号无效。' -ForegroundColor Red
    exit 1
}
$suffix = $operators[$idx].Suffix
Write-Host ("已选：" + $operators[$idx].Name) -ForegroundColor Green
Write-Host ''

# ---- 2. 学号 ----
$account = Read-Host '请输入学号'
if ([string]::IsNullOrWhiteSpace($account)) {
    Write-Host '学号不能为空。' -ForegroundColor Red
    exit 1
}
Write-Host ''

# ---- 3. 密码（两次输入，不回显）----
$pwd1 = Read-Host '请输入校园网密码' -AsSecureString
$pwd2 = Read-Host '请再次输入确认' -AsSecureString
$plain1 = SecureToPlain $pwd1
$plain2 = SecureToPlain $pwd2
if ($plain1 -ne $plain2 -or $plain1.Length -eq 0) {
    Write-Host '两次密码不一致或为空，请重来。' -ForegroundColor Red
    exit 1
}
$pwdEncrypted = $pwd1 | ConvertFrom-SecureString   # DPAPI 加密串，仅本机本用户可解密
Write-Host ''

# ---- 4. 是否已存在旧配置 ----
if (Test-Path -LiteralPath $ConfigPath) {
    $ans = Read-Host '检测到已有 config.json，是否覆盖？[y/N]'
    if ($ans -notin @('y','Y','yes','YES')) {
        Write-Host '已取消，未改动原有配置。' -ForegroundColor Yellow
        exit 0
    }
}

# ---- 5. 生成配置 ----
$cfg = [ordered]@{
    portalHost        = '10.1.99.100'
    portalPort        = 801
    accountId         = $account
    operatorSuffix    = $suffix
    passwordPlain     = ''          # 若想明文存储，可手动填入；留空则用下面的 DPAPI 加密
    passwordEncrypted = $pwdEncrypted
    onlineProbes      = @('223.5.5.5:443', '119.29.29.29:443')
    pollSeconds       = 6
    retryBaseSeconds  = 5
    retryMaxSeconds   = 60
    verifyTries       = 3
    verifyGapSeconds  = 3
    notify            = $true
    logFile           = (Join-Path $DIR 'wxxy-login.log')
    ssid              = 'i-wxxy'
}
$cfg | ConvertTo-Json | Out-File -LiteralPath $ConfigPath -Encoding UTF8
Write-Host ("已生成配置：" + $ConfigPath) -ForegroundColor Green

# ---- 6. 可选：立即测试登录 ----
Write-Host ''
$doTest = Read-Host '是否现在测试登录一次？[y/N]'
if ($doTest -in @('y','Y','yes','YES')) {
    Write-Host '开始测试...' -ForegroundColor Yellow
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $DIR 'login-wifi.ps1')
    Write-Host ''
    Write-Host ('测试结束。若上面显示 登录结果：ok/online 表示成功。日志见 ' + $cfg.logFile) -ForegroundColor Yellow
}

# ---- 7. 注册开机自启（启动文件夹快捷方式）----
Write-Host ''
$reg = Read-Host '是否注册开机自启（登录桌面后自动后台登录）？[Y/n]'
if ($reg -notin @('n','N','no','NO')) {
    $startupDir = [Environment]::GetFolderPath('Startup')
    $lnkPath = Join-Path $startupDir 'i-wxxy-auto-login.lnk'
    try {
        $shell = New-Object -ComObject WScript.Shell
        $lnk = $shell.CreateShortcut($lnkPath)
        $lnk.TargetPath = (Get-Command powershell.exe).Source
        $lnk.Arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$DIR\monitor.ps1`" -ConfigPath `"$ConfigPath`""
        $lnk.WorkingDirectory = $DIR
        $lnk.WindowStyle = 7   # minimized
        $lnk.Description = 'i-wxxy 校园网自动登录后台监视器'
        $lnk.Save()
        Write-Host ("开机自启已注册：" + $lnkPath) -ForegroundColor Green
    } catch {
        Write-Host ('注册自启失败：' + $_.Exception.Message) -ForegroundColor Red
        Write-Host '可稍后手动把 monitor.ps1 的快捷方式放进启动文件夹。'
    }
}

Write-Host ''
Write-Host '---------------- 完成 -----------------' -ForegroundColor Green
Write-Host ('  配置      ' + $ConfigPath)
Write-Host ('  日志      ' + $cfg.logFile)
Write-Host '  手动登录  install.cmd / run-login.cmd，或直接运行 login-wifi.ps1'
Write-Host '  立即试跑  现在运行 run-monitor.cmd（若刚才没注册自启，会占用前台窗口）'
Write-Host '  卸载      运行 uninstall.cmd'
Write-Host '  说明      详见同目录 方案说明.md'
Write-Host '----------------------------------------' -ForegroundColor Green
Write-Host ''
Write-Host '提示：如果这台电脑只有一个账号 / 不再需要，可以放心。密码已 DPAPI 加密，'
Write-Host '仅本机当前 Windows 用户可解密；若以后换 Windows 用户或换机器，请重跑 install.ps1。'
