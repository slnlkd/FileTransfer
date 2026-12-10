param(
    [Parameter(Mandatory = $true)]
    [string]$PublishDirectory
)

# 客户端发布时把本机 publishing.json 写入发布目录：保留服务器列表、补齐源码路径，
# 并默认关闭发布入口，避免把本机发布能力原样带到分发包中。
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$source = Join-Path $root 'RemoteFiles.Client\publishing.json'
if (-not (Test-Path -LiteralPath $source -PathType Leaf)) {
    Write-Host '未找到本机 publishing.json，跳过发布配置生成。'
    exit 0
}

$settings = Get-Content -LiteralPath $source -Raw -Encoding UTF8 | ConvertFrom-Json
$settings | Add-Member -NotePropertyName enabled -NotePropertyValue $false -Force
$settings | Add-Member -NotePropertyName sourceDirectory -NotePropertyValue $root -Force
$json = $settings | ConvertTo-Json -Depth 10

$target = Join-Path $PublishDirectory 'publishing.json'
[IO.File]::WriteAllText($target, $json, [Text.UTF8Encoding]::new($false))
Write-Host "已生成发布配置：$target"
