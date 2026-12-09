#Requires -RunAsAdministrator
param(
    [string]$InstallDir = 'C:\Program Files (x86)\SsmsExtPoc',
    [string]$SsmsIdeDir = 'C:\Program Files (x86)\Microsoft SQL Server Management Studio 19\Common7\IDE',
    [string]$SsmsUserDataName = '19.0_IsoShell'
)
$ErrorActionPreference = 'Stop'

if (Get-Process -Name Ssms -ErrorAction SilentlyContinue) {
    throw 'SSMS 執行中，請先關閉 SSMS 再移除。'
}

$extDir = Join-Path $SsmsIdeDir 'Extensions\SsmsExtPoc'
foreach ($p in $extDir, $InstallDir) {
    if (Test-Path $p) { Remove-Item $p -Recurse -Force; Write-Host "已刪除：$p" }
}

$flag = Join-Path $SsmsIdeDir 'Extensions\extensions.configurationchanged'
if (Test-Path $flag) { (Get-Item $flag).LastWriteTime = Get-Date }

$cache = Join-Path $env:LOCALAPPDATA "Microsoft\SQL Server Management Studio\$SsmsUserDataName\ComponentModelCache"
if (Test-Path $cache) { Remove-Item $cache -Recurse -Force }

Write-Host '移除完成。' -ForegroundColor Green
