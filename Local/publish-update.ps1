<#
.SYNOPSIS
  生成 FileTransfer.Client 的内网静默更新包和 manifest.json。

.DESCRIPTION
  输出目录只包含可直接部署的两个文件：
    manifest.json
    FileTransfer.Client-<版本>-win-x64.zip
  把这两个文件复制到服务端程序目录的 updates 文件夹即可。

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File .\Local\publish-update.ps1 -Version 1.6.2 -Notes "修复..."
  powershell -NoProfile -ExecutionPolicy Bypass -File .\Local\publish-update.ps1 -Version 1.6.2 -NotesFile .\notes.txt -Destination D:\RPASoftwares\FileTransfer\FileTransfer.Server\updates
#>
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('\A(?:0|[1-9][0-9]{0,4})(?:\.(?:0|[1-9][0-9]{0,4})){2}\z')]
    [string]$Version,
    [string]$Notes = '',
    [string]$NotesFile = '',
    [string]$Destination = ''
)

$ErrorActionPreference = 'Stop'
if (-not [string]::IsNullOrWhiteSpace($NotesFile)) {
    $Notes = [IO.File]::ReadAllText((Resolve-Path -LiteralPath $NotesFile), [Text.Encoding]::UTF8).Trim()
}
$root = Split-Path -Parent $PSScriptRoot

# Record the source used for this new package, so the next release can select its commit range.
$releaseSourceCommit = ''
$releaseSourceDirty = $true
if (Get-Command git -ErrorAction SilentlyContinue) {
    $releaseSourceCommit = (git -C $root rev-parse --verify HEAD 2>$null | Out-String).Trim()
    if ($LASTEXITCODE -eq 0 -and $releaseSourceCommit -match '\A[0-9a-f]{40,64}\z') {
        $releaseSourceStatus = git -C $root status --porcelain=v1 --untracked-files=all
        if ($LASTEXITCODE -ne 0) { throw '无法核对发布源码状态' }
        $releaseSourceDirty = -not [string]::IsNullOrWhiteSpace(($releaseSourceStatus | Out-String))
    } else { $releaseSourceCommit = '' }
}

# 交付目录：只放 manifest.json 和 zip，避免把 publish 构建产物一起拷到服务端。
$output = Join-Path $root "artifacts\updates\$Version"
if (Test-Path -LiteralPath $output) { throw "发布目录已存在：$output" }
$working = Join-Path $root "artifacts\publish\updates\$Version-$([Guid]::NewGuid().ToString('N'))"
$publish = Join-Path $working 'client'
New-Item -ItemType Directory -Force -Path $publish | Out-Null

Write-Host "正在发布 FileTransfer.Client v$Version …"
$project = Join-Path $root 'RemoteFiles.Client\RemoteFiles.Client.csproj'
# 自包含发布需要下载运行时包；用户级 NuGet 缓存可能只有读取权限。
# 使用工作区内的持久缓存，供后续发布复用，不修改全局配置或目录权限。
$cacheRoot = Join-Path $root 'artifacts\nuget'
$previousPackages = $env:NUGET_PACKAGES
$previousHttpCache = $env:NUGET_HTTP_CACHE_PATH
try {
    $env:NUGET_PACKAGES = Join-Path $cacheRoot 'packages'
    $env:NUGET_HTTP_CACHE_PATH = Join-Path $cacheRoot 'http-cache'
    New-Item -ItemType Directory -Force -Path $env:NUGET_PACKAGES, $env:NUGET_HTTP_CACHE_PATH | Out-Null
    dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false "-p:Version=$Version" -o $publish
    if ($LASTEXITCODE -ne 0) { throw '客户端发布失败' }
} finally {
    $env:NUGET_PACKAGES = $previousPackages
    $env:NUGET_HTTP_CACHE_PATH = $previousHttpCache
}
$assembly = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $publish 'FileTransfer.Client.dll'))
if ($assembly.Version.ToString(3) -ne $Version) { throw '客户端程序集与更新清单版本不一致。' }

Copy-Item -LiteralPath (Join-Path $root 'README.md') -Destination $publish
$zipName = "FileTransfer.Client-$Version-win-x64.zip"
$zip = Join-Path $working $zipName
Compress-Archive -Path (Join-Path $publish '*') -DestinationPath $zip -Force
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash
$manifest = @{
    version = $Version
    file    = $zipName
    sha256  = $hash
    notes   = $Notes
    sourceCommit = $releaseSourceCommit
    sourceDirty  = $releaseSourceDirty
} | ConvertTo-Json
# 显式写成无 BOM 的 UTF-8，避免不同 PowerShell 版本的编码差异。
[IO.Directory]::CreateDirectory((Split-Path -Parent $output)) | Out-Null
New-Item -ItemType Directory -Path $output | Out-Null
[IO.File]::Move($zip, (Join-Path $output $zipName))
$zip = Join-Path $output $zipName
[IO.File]::WriteAllText((Join-Path $output 'manifest.json'), $manifest, [Text.UTF8Encoding]::new($false))

if (-not [string]::IsNullOrWhiteSpace($Destination)) {
    & (Join-Path $PSScriptRoot 'install-client-update.ps1') -SourceDirectory $output -Destination $Destination
}

Write-Host ''
Write-Host ("交付目录：{0}" -f $output)
Write-Host ("更新包：{0}（{1:N1} MB）" -f $zip, ((Get-Item $zip).Length / 1MB))
Write-Host ("SHA256：{0}" -f $hash)
Write-Host '把交付目录里的 manifest.json 和 zip 两个文件复制到服务端 updates 文件夹；不要复制版本目录或 publish 目录。'
