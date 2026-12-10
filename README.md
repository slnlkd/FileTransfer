# 文件互传与远程文件管理

基于 C#、.NET 10 和 WPF 的 Windows 局域网工具，提供文件传输和远程文件管理两套客户端 / 服务端程序。

## 功能

- **文件传输**：共享文件或文件夹，多连接并发下载，支持暂停、断点续传和 SHA-256 完整性校验。
- **远程文件管理**：浏览共享目录、上传和删除文件、查看图片、编辑文本，以及管理 EXE 程序的运行状态。
- **统一界面**：四个程序共用同一套主题、按钮层级和底部状态栏；远程文件管理提供可点击路径面包屑，传输状态和进度集中显示。
- **复制粘贴**：右键“复制”或 `Ctrl+C` 复制远程文件/文件夹，支持 `Ctrl+A` 全选和多选；在资源管理器中按 `Ctrl+V` 即可保存到本地。
- **拖拽**：从资源管理器拖入文件或文件夹可直接上传；把右侧文件/文件夹拖到资源管理器即可保存到本地。
- **图片查看**：保留当前画面并后台预取相邻图片，切换不再黑屏；底部提供缩略图条、页码跳转和回到当前图片。
- **大目录**：列表按 500 条分页，滚动到底部自动加载；切换排序时自动取回全部条目。
- **传输信息**：下载列表显示实时速度和预计剩余时间。
- **界面记忆**：保存窗口大小、位置和列表列宽。
- **协议握手**：客户端与服务端启动时校验协议版本，不一致会提示更新两端。
- **夜间模式**：右上角图标一键切换日间/夜间，偏好全局保存，四个程序共用。
- **自动更新**：客户端连接后自动检查服务端 `updates` 目录，内网静默下载、校验并替换重启。
- **服务端日志**：活动日志可折叠、按级别着色，支持复制和清空。
- **可取消操作**：打包下载、压缩和上传过程中可以点击“取消”中止。
- **断线重试**：列表、文本和图片请求遇到网络中断会自动重试一次，并给出更明确的连接错误提示。
- **压缩下载**：在服务端创建 ZIP，或将文件夹打包下载。
- **日志**：使用 Serilog 记录运行信息，方便排查问题。

## 环境要求

- Windows 10 / 11
- 运行**完整版**发布包：无需安装 .NET 运行时
- 运行**精简版**发布包：需要安装 [.NET 10 桌面运行时](https://dotnet.microsoft.com/download/dotnet/10.0)
- 从源码构建：需要 .NET 10 SDK，或安装支持 .NET 10 的 Visual Studio 及“.NET 桌面开发”工作负载

## 下载发布包

每个版本提供两个压缩包，按需选择：

| 发布包 | 体积 | 说明 |
| --- | --- | --- |
| `FileTransfer-<版本>-win-x64.zip` | 约 65 MB | 完整版。四个程序共用一份 .NET 运行时，解压即用，无需安装 .NET。 |
| `FileTransfer-<版本>-win-x64-framework.zip` | 约 1 MB | 精简版。框架依赖，四个程序分别放在独立目录，运行前需安装 .NET 10 桌面运行时。 |

完整版解压后，四个程序位于同一个目录：

```text
FileTransfer/
├─ FileTransfer.Client.exe   远程文件管理客户端
├─ FileTransfer.Server.exe   远程文件管理服务端
├─ Transfer.Client.exe       文件传输客户端
├─ Transfer.Server.exe       文件传输服务端
└─ README.md
```

这些程序共用同目录下的运行时文件，请**不要单独移动某个 exe**，否则可能无法启动。精简版则可以把单个程序目录整体拷走使用。

## 快速开始

从源码运行时，先在项目目录打开 PowerShell 并构建解决方案：

```powershell
dotnet build .\FileTransfer.sln -c Release
```

使用发布包时无需构建，解压后直接双击对应的 `.exe`：先启动服务端并设置共享目录和端口，再用客户端连接服务端 IP 和端口。

### 文件传输

分别启动服务端和客户端：

```powershell
.\Start-Server.ps1
# 在另一个终端运行
.\Start-Client.ps1
```

1. 在服务端添加共享文件或文件夹，点击“启动服务”（默认 TCP 端口 **9500**）。
2. 在客户端填写服务端 IP 和端口，连接并选择下载目录。
3. 选择文件或文件夹开始下载；暂停后可在相同目录继续下载。

### 远程文件管理

```powershell
.\Start-RemoteServer.ps1
# 在另一个终端运行
.\Start-RemoteClient.ps1
```

在服务端选择共享根目录并启动服务（默认 TCP 端口 **9501**），然后在客户端填写服务端 IP 和端口连接。

同一台电脑测试可使用 `127.0.0.1`；跨电脑连接请使用服务端局域网 IP，并按需放行对应防火墙端口。

## 可选：NG 过滤和 NG 总览（RCMDB）

远程文件管理客户端支持按机台和日期筛选 NG 截图文件夹，并查看 NG 标注进度。两个功能都需要在服务端配置 Oracle 连接。

1. 将 `ngfilter.example.json` 复制到 `FileTransfer.Server.exe` 所在目录，命名为 `ngfilter.json`，填入实际连接字符串。
2. 重启服务端并点击“启动服务”，然后在客户端勾选“NG 过滤”或打开机台目录查看 NG 总览。
3. 只对 `A6` 开头的机台目录和日期目录生效；未配置时状态栏会提示“服务端未启用目录过滤”。

真实 `ngfilter.json` 已在 `.gitignore` 中排除，请勿提交。需要带该功能的自包含发布包时，运行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Local\publish-ng.ps1
```

## 客户端自动更新

客户端连接成功后会自动检查更新（连接期间每 30 分钟再查一次）。平时不显示更新按钮，只有发现新版本时右上角才出现蓝色更新图标；点击后由客户端自己下载、校验 SHA-256、替换文件并自动重启，不需要打开网页或手动安装。

更新包通过现有 TCP 端口分发，放在服务端程序目录下的 `updates` 文件夹：

```text
服务端目录\
  FileTransfer.Server.exe
  updates\
    manifest.json
    FileTransfer.Client-1.6.2-win-x64.zip
```

在 GitHub 的 **Actions → 内网发版与 CI → Run workflow** 中填写客户端版本和更新说明。流水线运行 Release 构建、冒烟测试和完整 WPF 回归，通过后可下载 `FileTransfer.Client-<版本>-update` 产物。勾选「同时生成服务端部署包」时，还会生成单独的服务端 ZIP，版本沿用服务端项目版本。

发布和日常使用共用同一个客户端。需要发布时，在 `RemoteFiles.Client` 项目目录创建 `publishing.json`，保存下面的内容。解决方案资源管理器会在 `RemoteFiles.Client` 项目下显示这份文件。保留它作为本地未跟踪配置。从独立安装目录运行时，将配置放到 `FileTransfer.Client.exe` 同目录，并设置 `sourceDirectory` 指向本机源码仓库，例如 `D:\\Code\\RPAFileTransfer`。程序优先读取自身目录的配置，没有时读取源码项目的配置。相对源码路径以配置所在目录为基准；配置不会随普通更新包分发，修改开关后需重启客户端。

```json
{
  "enabled": true,
  "sourceDirectory": "D:\\Code\\RPAFileTransfer",
  "servers": [
    { "host": "10.100.40.181", "port": 9599, "directory": "FileTransfer.Server/updates" },
    { "host": "10.100.40.182", "port": 9599, "directory": "FileTransfer.Server/updates" },
    { "host": "10.100.40.183", "port": 9599, "directory": "FileTransfer.Server/updates" }
  ]
}
```

客户端源码按功能归组：`Publishing` 为发布流程，`Reports` 为标注报表，`Updates` 为自动更新，`Controls` 为控件，`Settings` 为连接配置，`Diagnostics` 为日志窗口。`Infrastructure/ClientServices.cs` 在应用启动时通过依赖注入容器统一组装配置、更新、网络端点工厂、连接会话和主窗口，应用退出释放容器。`ClientSession` 管理当前连接及取消令牌，重连和关窗会取消旧请求；取消关闭时会话保持有效。窗口标题和更新比较读取客户端自身程序集版本。

报表查询、筛选、排序和分页由 `Reports/AnnotationReportViewModel.cs` 管理，通过 `IAnnotationReportQuery` 接收数据，默认工厂在 ClientServices 注册。共享浏览器的互斥及取消由 `BrowserOperationState` 管理，图片解码、200 MiB LRU 缓存和相邻预取由 `Shared/Viewers/ImageLoadingService.cs` 管理。状态与缓存边界可通过 `report-state` 和 `viewer-state` 专项验证，无需打开业务窗口。

服务端后续目录分页使用最多 10 秒、8 个目录及合计 100,000 条目的快照缓存，首屏请求重新扫描；本程序写入会主动失效，外部目录变动通过目录修改时间与到期策略检查。首次扫描仍需枚举与自然排序，不是文件系统原生分页。上传最多 3 路并发接收，接收和校验在全局写锁外进行，持锁重新验证并提交，旧文件在失败时保留。

新客户端可把机型、批次、分析人员和分类作为可选报表筛选发送到服务端，Oracle 使用参数绑定下推，服务端统一复核匹配规则。范围统计以机台、日期、完整批次去重，一次仓储/SQL 查询覆盖所选日期；连接旧服务端时仅在明确不支持范围命令后回退逐日查询，每个端点实例只探测一次。旧客户端继续使用原接口，新客户端连接旧服务端也保留客户端筛选。需要更新服务端才能获得服务器侧优化；本轮报表仍在筛选后的结果中分页，完整数据库分页需另行设计。可用冒烟参数 `--performance-only` 验证 I/O 行为，不代表已完成生产 Oracle 压测。

共享代码通过项目链接归入 `Infrastructure`、`Viewers`、`Annotations` 等分组，实体文件仍由 `Shared` 维护。`publishing.json` 保留在项目根目录；日志配置虽然显示在 `Settings` 下，构建及部署后仍位于程序同目录。智能体协作约定见 `AGENTS.md`，当前阶段与交接提示见 `docs/NEXT_AGENT.md`。

客户端发布包在 `FileTransfer.Client.exe` 同目录自带 `publishing.json`，包含发布服务器和源码路径，默认关闭发布入口。发布人员在能访问该源码路径的电脑上把 `enabled` 改为 `true`，重启客户端即可显示「发布更新」。打包时从源码项目下的配置读取服务器列表，源码路径未填写时使用当前源码根目录。

首次点击「发布更新」显示本地准备进度，生成版本号和发布说明，再执行 Release 构建、冒烟检查和打包。完成后打开发布窗口，上方显示固定的版本和说明，下方按名称和 IP 列出服务器。点击各台右侧的发布图标，确认后打开该台上传进度，完成时提示成功并返回列表。

当前发布记录保存在 `artifacts/publish/current-release.json`，关闭窗口或重启客户端后再次点击「发布更新」，继续使用原来的版本、说明和更新包。窗口会核对各台服务器的版本、文件名和 SHA-256，内容一致时显示已发布图标。首次没有发布记录时会接续本地已有的最新有效更新包。只有点击「创建新版本」才重新构建，可以使用建议的下一个补丁版本，也可以输入 `2.2`，自动规范为 `2.2.0`。新版本必须高于本地和已读取的服务器版本；构建成功后才替换当前发布记录。各台服务器始终复用当前发布的同一个包。

名称可通过配置中的 `name` 修改，端口和共享目录通过 `port`、`directory` 修改。工作区有 Git 更改时优先使用 Local/release-notes.txt 中按功能分组的发布说明草稿，每次发布前维护本轮功能要点；没有草稿时列出 Git 更改。工作区没有更改时使用最近一条 Git 提交说明。执行构建的电脑需要 .NET SDK、PowerShell 7、Git 和可用的源码目录。首次建立 `updates` 和清单时可用下面的本地安装脚本。

也可以将客户端产物的外层 ZIP 解压一次，在能写入服务端 `updates` 目录的电脑上运行：

```powershell
pwsh -NoProfile -File .\Local\install-client-update.ps1 -SourceDirectory .\FileTransfer.Client-2.1.1-update -Destination D:\RPASoftwares\FileTransfer\FileTransfer.Server\updates
```

`-Destination` 也可使用有写权限的 UNC 路径。脚本校验 ZIP 的 SHA-256，先放好新包再切换 `manifest.json`，并保留旧 ZIP 供已经开始下载的客户端使用。需要更新服务端时，按现场部署流程替换服务端并重启，再发布依赖新接口的客户端。

也可以在本机生成更新包：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Local\publish-update.ps1 -Version 1.6.2 -Notes "本次更新说明"
# 打包后通过相同的安装脚本发布到服务端 updates 目录
powershell -NoProfile -ExecutionPolicy Bypass -File .\Local\publish-update.ps1 -Version 1.6.2 -Notes "本次更新说明" -Destination D:\RPASoftwares\FileTransfer\FileTransfer.Server\updates
```

脚本输出 `artifacts\updates\<版本>\`，里面只有 `manifest.json` 和 zip 两个文件，直接复制到服务端 `updates` 目录即可，不要复制版本目录本身。

`manifest.json` 格式：

```json
{
  "version": "1.6.2",
  "file": "FileTransfer.Client-1.6.2-win-x64.zip",
  "sha256": "更新包的 SHA-256",
  "notes": "更新说明"
}
```

注意事项：

- 客户端必须解压到普通用户可写的目录（例如 `D:\Tools\FileTransfer.Client`），否则替换文件会失败。
- 更新包只包含 `FileTransfer.Client` 发布目录内容，不包含服务端和 Transfer 程序。
- 更新日志在客户端部署目录的 `Logs\update.log`。更新暂存在同目录下的 `Update\`，逐个替换程序文件并保留已有的 `logging.json`、`publishing.json` 和本地设置。

## 自检

```powershell
dotnet run --project .\Transfer.SmokeTests -c Release
dotnet run --project .\Transfer.WindowTests -c Release
```

## 注意事项

- 程序面向可信局域网，协议**没有身份认证和 TLS**。远程文件管理客户端可在共享根目录内执行读写及 EXE 管理操作，请谨慎选择共享目录和网络环境。
- 断点续传需要保留下载目录中的 `.part` 和 `.part.json` 文件；ZIP 下载和远程文件管理上传不支持断点续传。
- 配置文件与各程序的 EXE 放在一起，应用日志在 `Logs\<程序名>\`。剪贴板、拖拽和更新缓存分别位于部署目录下的 `Clipboard\`、`Drag\` 和 `Update\`。运行账号需要对部署目录有写权限。
- 远程文件管理客户端自 v1.6.10 起，会在启动时从旧配置目录自动补齐服务端连接、主题、窗口布局和标注操作人配置，保留安装目录已有的配置。服务端从旧版本迁移时，先退出程序，再把所需的 `ngfilter.json`、`remote-server.json` 和 `annotations.json` 复制到对应 EXE 所在目录。
