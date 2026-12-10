# 客户端发布配置随包交付（实施记录）

## 目标

客户端发布包携带一份部署用 `publishing.json`：保留本机配置中的服务器列表，补齐源码路径，并默认关闭发布入口。已安装客户端的自动更新仍保留现场自己的配置，不被发布包覆盖。

## 实现

- `RemoteFiles.Client/RemoteFiles.Client.csproj` 的 `WriteClientPublishingSettings` 目标在 `Publish` 之后执行，调用 `Local/Write-ClientPublishingSettings.ps1 -PublishDirectory "$(PublishDir)\."`。
- `Local/Write-ClientPublishingSettings.ps1` 读取 `RemoteFiles.Client/publishing.json`（未跟踪的本地配置），写入发布目录：
  - `enabled` 固定为 `false`，分发客户端不显示“发布更新”入口；
  - `sourceDirectory` 指向当前仓库根目录，供本机重新启用发布时定位源码；
  - 其余字段（服务器名称、地址、端口、相对目录等）原样保留。
- 本地没有 `publishing.json` 时脚本直接跳过并退出 0，不影响干净克隆或普通发布。
- 输出为无 BOM 的 UTF-8 JSON。`Local/publish-update.ps1` 随后把整个发布目录压缩为更新包，因此配置随 ZIP 交付。

## 故障与修复（2026-12-10）

用户发布 2.2.6/2.2.7 时构建失败，日志 `artifacts/publish/local-release-2.2.7-*.log` 显示：

```
-File 形式参数的实际参数“...\Local\Write-ClientPublishingSettings.ps1”不存在
error MSB3073 ... 已退出，代码为 -196608
```

原因是 csproj 目标已加入工作区，但脚本尚未创建。补齐脚本后，用 `dotnet publish` 输出到 `artifacts/verification/publish-settings-check` 验证：退出码 0，发布目录生成 `publishing.json`，`enabled=false`、`sourceDirectory` 为仓库根、3 个服务器条目保留，程序集版本生效。验证目录已清理。

运行中的发布窗口重试时会重新执行构建，无需重启客户端。

## 边界

- 不读取或输出本机配置中的令牌等内容到文档或日志。
- 同版本包仍不可用不同内容覆盖；该脚本只影响新构建的包。
- 本次未修改线上文件、当前发布记录或服务器。
