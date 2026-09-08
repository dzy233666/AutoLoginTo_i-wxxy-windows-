#requires -Version 5.1
<#
  reset.ps1 —— 清空本目录里的个人账号信息，把项目还原成"可分享的干净状态"

  会删除：
    config.json     （含你的学号 + 加密后的密码）
    wxxy-login.log  （日志，含你的学号）
    .monitor.stop   （若有遗留停止标记）

  不会删除：脚本本身、方案说明.md。也不会动你电脑上的"开机自启"。
  分享给同学前请运行本脚本；同学拿到后自行运行 install.cmd 填入他们自己的学号密码。
#>
$ErrorActionPreference = 'Continue'

function Get-ScriptDir {
    if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
}
$DIR = Get-ScriptDir

Write-Host '正在清空个人账号信息...' -ForegroundColor Cyan
$targets = @('config.json', 'wxxy-login.log', '.monitor.stop')
foreach ($name in $targets) {
    $p = Join-Path $DIR $name
    if (Test-Path -LiteralPath $p) {
        Remove-Item -LiteralPath $p -Force
        Write-Host ("已删除  " + $name) -ForegroundColor Green
    } else {
        Write-Host ("跳过    " + $name + "（不存在）")
    }
}

Write-Host ''
Write-Host '完成。现在整个文件夹不含你的学号/密码，可以放心分享。' -ForegroundColor Green
Write-Host ''
Write-Host '几点提醒：' -ForegroundColor Yellow
Write-Host '1) 这台电脑的"开机自启"仍在：因为没有 config.json，下次开机监视器会提示缺配置而自动退出，'
Write-Host '   不会误登录。若想彻底移除自启，请运行 uninstall.cmd（会同时删自启和可选删日志）。'
Write-Host '2) 若你之后还要自己用：直接重新运行 install.cmd 填入你的学号密码即可。'
Write-Host '3) 同学使用方法：解压后双击 install.cmd，选择运营商（默认电信）、填入 TA 自己的学号密码。'
