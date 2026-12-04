<#
.SYNOPSIS
  将解压后的客户端更新产物安装到服务端 updates 目录。
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SourceDirectory,
    [Parameter(Mandatory)][string]$Destination
)

$ErrorActionPreference = 'Stop'
$source = (Resolve-Path -LiteralPath $SourceDirectory).ProviderPath
$manifestJson = [IO.File]::ReadAllText((Join-Path $source 'manifest.json'))
$manifest = $manifestJson | ConvertFrom-Json
if ($manifest.version -isnot [string] -or $manifest.version -notmatch '\A(?:0|[1-9][0-9]{0,4})(?:\.(?:0|[1-9][0-9]{0,4})){2}\z' -or
    $manifest.file -isnot [string] -or $manifest.file -ne "FileTransfer.Client-$($manifest.version)-win-x64.zip" -or
    $manifest.sha256 -isnot [string] -or $manifest.sha256 -notmatch '\A[0-9a-fA-F]{64}\z') {
    throw '客户端更新清单无效。'
}
$sourceZip = Join-Path $source $manifest.file
if ((Get-FileHash -LiteralPath $sourceZip -Algorithm SHA256).Hash -ne $manifest.sha256) {
    throw '客户端更新包的 SHA-256 与清单不一致。'
}

$destinationPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
[IO.Directory]::CreateDirectory($destinationPath) | Out-Null
$manifestPath = Join-Path $destinationPath 'manifest.json'
$zipPath = Join-Path $destinationPath $manifest.file
$suffix = [Guid]::NewGuid().ToString('N')
$stagedZip = Join-Path $destinationPath ".$suffix.zip.tmp"
$stagedManifest = Join-Path $destinationPath ".$suffix.manifest.tmp"
$lockPath = Join-Path $destinationPath '.client-update.lock'

# 发布端串行更新，锁文件可以重复使用。下载端仍可读取原有的 ZIP。
$installLock = [IO.File]::Open($lockPath, [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::Write, [IO.FileShare]::None)
try {
    $hasManifest = [IO.File]::Exists($manifestPath)
    if ($hasManifest) {
        $current = [IO.File]::ReadAllText($manifestPath) | ConvertFrom-Json
        if ([version]$current.version -gt [version]$manifest.version) {
            throw "当前发布版本 $($current.version) 高于 $($manifest.version)。"
        }
        if ([version]$current.version -eq [version]$manifest.version -and $current.sha256 -ne $manifest.sha256) {
            throw "版本 $($manifest.version) 已发布且校验值不同，请使用新版本号。"
        }
    }

    if ([IO.File]::Exists($zipPath)) {
        if ((Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash -ne $manifest.sha256) {
            throw "目标目录中的 $($manifest.file) 已存在且校验值不同。"
        }
    } else {
        [IO.File]::Copy($sourceZip, $stagedZip)
        if ((Get-FileHash -LiteralPath $stagedZip -Algorithm SHA256).Hash -ne $manifest.sha256) {
            throw '目标目录中的临时更新包校验失败。'
        }
        [IO.File]::Move($stagedZip, $zipPath)
    }

    [IO.File]::WriteAllText($stagedManifest, $manifestJson, [Text.UTF8Encoding]::new($false))
    if ($hasManifest) {
        [IO.File]::Replace($stagedManifest, $manifestPath, [NullString]::Value)
    } else {
        [IO.File]::Move($stagedManifest, $manifestPath)
    }
    Write-Host "客户端 $($manifest.version) 已发布到 $destinationPath"
} finally {
    $installLock.Dispose()
    Remove-Item -LiteralPath $stagedZip, $stagedManifest -Force -ErrorAction SilentlyContinue
}
