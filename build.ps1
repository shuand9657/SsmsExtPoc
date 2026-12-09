param([string]$Configuration = 'Release')
$ErrorActionPreference = 'Stop'

$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$msbuild = & $vswhere -latest -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
if (-not $msbuild) { throw '找不到 MSBuild（需要 Visual Studio 2022）。' }

& $msbuild (Join-Path $PSScriptRoot 'SsmsExtPoc.sln') /restore /t:Rebuild /p:Configuration=$Configuration /v:m /nologo
if ($LASTEXITCODE -ne 0) { throw "建置失敗（exit $LASTEXITCODE）" }
