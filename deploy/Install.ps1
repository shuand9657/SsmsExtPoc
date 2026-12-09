#Requires -RunAsAdministrator
<#
  Redgate 式部署：
    DLL      → $InstallDir（真正的程式）
    pkgdef   → SSMS\Extensions\SsmsExtPoc（只是指標，CodeBase 指向 $InstallDir）
#>
param(
    [string]$Configuration = 'Release',
    [string]$InstallDir = 'C:\Program Files (x86)\SsmsExtPoc',
    [string]$SsmsIdeDir = 'C:\Program Files (x86)\Microsoft SQL Server Management Studio 19\Common7\IDE',
    [string]$SsmsUserDataName = '19.0_IsoShell'
)
$ErrorActionPreference = 'Stop'

$binDir = Join-Path $PSScriptRoot "..\src\SsmsExtPoc\bin\$Configuration" | Resolve-Path
$extDir = Join-Path $SsmsIdeDir 'Extensions\SsmsExtPoc'

if (Get-Process -Name Ssms -ErrorAction SilentlyContinue) {
    throw 'SSMS 執行中，請先關閉 SSMS 再安裝。'
}
if (-not (Test-Path (Join-Path $binDir 'SsmsExtPoc.pkgdef'))) {
    throw "找不到建置輸出：$binDir（請先執行 build.ps1）"
}

New-Item -ItemType Directory -Force $InstallDir | Out-Null
Copy-Item (Join-Path $binDir 'SsmsExtPoc.dll'), (Join-Path $binDir 'SsmsExtPoc.pdb') $InstallDir -Force

New-Item -ItemType Directory -Force $extDir | Out-Null
$pkgdef = Get-Content (Join-Path $binDir 'SsmsExtPoc.pkgdef') -Raw
$pkgdef = $pkgdef.Replace('$PackageFolder$', $InstallDir.TrimEnd('\'))
[IO.File]::WriteAllText((Join-Path $extDir 'SsmsExtPoc.pkgdef'), $pkgdef, [Text.Encoding]::Unicode)
Copy-Item (Join-Path $binDir 'extension.vsixmanifest') $extDir -Force

# 通知 Shell 重新掃描 Extensions（更新時間戳記即可）
$flag = Join-Path $SsmsIdeDir 'Extensions\extensions.configurationchanged'
if (Test-Path $flag) { (Get-Item $flag).LastWriteTime = Get-Date } else { New-Item -ItemType File $flag | Out-Null }

# 清除 MEF/元件快取，避免載入舊版
$cache = Join-Path $env:LOCALAPPDATA "Microsoft\SQL Server Management Studio\$SsmsUserDataName\ComponentModelCache"
if (Test-Path $cache) { Remove-Item $cache -Recurse -Force }

Write-Host "安裝完成：" -ForegroundColor Green
Write-Host "  程式：$InstallDir"
Write-Host "  pkgdef：$extDir"
Write-Host '請重新啟動 SSMS 19，於「工具 > SSMS Ext PoC」確認選單。'
