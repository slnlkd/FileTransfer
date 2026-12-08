# 下一个智能体交接

最后更新：2026-12-08，第四阶段及更新弹窗修复已通过 Git 更改审查。先读根目录 `AGENTS.md`，再核对源码和工作区，本文不是永久不变的运行状态。

## 用户目标与当前指令

目标是提高稳定性、性能、可读性和扩展性，降低项目臃肿程度。按阶段执行，每阶段验证后汇报；未经要求不继续下一阶段、不提交、不发版。本轮授权的第四阶段已完成，第五阶段须以用户新指令为准。

2026-12-08 用户另行授权“审查 Git 更改，没问题就推送代码”。同一个独立审查智能体已完成相对 HEAD a3547b2 的全部暂存/未暂存/未跟踪更改与搬迁配对审查，未发现阻止提交的可行动问题。本轮重新执行 Release 构建（0 警告、0 错误）、212 项冒烟和完整 WPF 回归，全部通过，日志为本机 `artifacts/review-20261208-smoke.log`、`review-20261208-wpf.log`。

此轮仅提交并推送源码、测试和文档到当前 main，不生成应用版本标签、不部署。提交清单排除现场配置、publishing.json、发布包及临时产物；实际提交/推送状态与编号请以 git log 和 origin/main 核对，文档不硬编码自身提交编号。

## 已完成

1. 客户端目录按 Publishing、Reports、Updates、Controls、Settings、Diagnostics 归组，共享链接按职责显示。
2. 第一阶段清理旧画图分支、两个未调用方法及 28 个旧产物目录，释放约 3.84 GiB。完整更新版本与当前包保留。
3. 第二阶段接入 Microsoft.Extensions.DependencyInjection 10.0.0。App 经 ClientServices 创建主窗口，ClientSession 管理端点和取消；重连、取消关闭、关窗和未完成握手均有专项检查。项目版本对齐 2.2.0，窗口标题及更新比较读取自身程序集。
4. 第三阶段维护了 AGENTS 与本交接文档，抽取报表 ViewModel、浏览器操作互斥和图片读取缓存服务。报表通过 IAnnotationReportQuery 接收数据，由 ClientServices 注册工厂；窗口保留控件交互。图片预取支持独立取消等待、LRU 淘汰、完成后释放预取引用及取消后的迟到异常隔离。
5. 第四阶段增加有界目录分页快照缓存，将上传接收/哈希移出写锁并限制为 3 路接收，提交时持锁重新校验；报表可选筛选下推服务端和 Oracle，新增范围统计和旧服务端逐日回退。范围统计 SQL 按机台、日期、完整批次去重与关联，避免跨日合并。

第二阶段历史验证：Release、195 项冒烟与完整 WPF 回归通过；独立进程中的真实 App 入口经 DI 显示 v2.2.0 并正常退出。

第三阶段最终验证：Release 0 警告、0 错误；195 项冒烟通过；报表状态、图片/操作状态、报表窗口和图片窗口专项通过；最后缓存修正后的完整 WPF 回归通过。证据在本机 `artifacts/stage-3-smoke.log`、`stage-3-wpf-final.log`，正式行为检查在测试项目中。后续修改仍须按范围重新验证。

第四阶段最终验证：Release 0 警告、0 错误，完整冒烟增至 212 项并全部通过，包含 17 项新增 I/O 行为检查；报表/SQL 绑定专项及完整 WPF 回归通过。日志为本机 `artifacts/stage-4-smoke.log`、`stage-4-report.log`、`stage-4-wpf.log`。没有连接生产 Oracle 做实际 SQL 执行计划或耗时验证，不能宣称完成生产压测。

## 本轮服务端交付

用户授权先生成服务端包，由用户手动替换。服务端项目版本从 1.6.21 升至 1.6.22，客户端保持 2.2.0。本地自包含包为 `artifacts/packages/FileTransfer.Server-1.6.22-win-x64.zip`，约 65.0 MiB，旁边有 `.zip.sha256` 校验文件；展开目录为 `artifacts/publish/server-1.6.22`。

已核对服务端程序集 1.6.22、自包含运行时、Oracle 驱动以及 ZIP 内 409 个文件与发布目录的 SHA-256 一致。包内排除 ngfilter.json、remote-server.json、logging.json、annotations.json、主题/layout 配置及 updates/Logs，附有服务端更新说明。替换时应停服退出、备份后覆盖原目录中的程序文件，不清空现场目录。未向服务器上传或部署，也未改客户端发布记录及 2.2.0 包。

此次版本修改后另行执行 Release 全解决方案构建（0 警告、0 错误）及 212 项冒烟，全部通过，日志为 `artifacts/server-1.6.22-smoke.log`。完整 WPF 回归使用第四阶段同一业务代码的通过结果，本次仅修改服务端版本号和交付文档，没有重复运行窗口回归。

## 当前阶段

后续局部修复：用户反馈长客户端更新说明使通用确认框撑出屏幕。新增 `RemoteFiles.Client/Updates/UpdateConfirmationWindow.cs`，固定 480×420 DIP（受工作区限制），版本摘要/按钮固定，正文只读且内部滚动。MainWindow 的更新确认改用此窗，不改下载或发布协议。Release 构建 0 警告、0 错误，`client-services` 专项新增 200 行长说明的滚动/按钮可见性检查并通过。本次没有重新发布客户端包，已有更新包不包含此修复；用户已反馈手动更新了服务端。

第四阶段已完成，详见 `docs/superpowers/plans/2026-12-07-stage-4-io-performance.md`。没有提交、发布或修改线上。浏览器与图片窗口仍有界面代码，项目尚未全面转成 MVVM；本轮有服务端及 SQL 修改，必须部署新服务端才能获得服务器侧收益。

第四阶段的明确边界：首次目录扫描仍是枚举和自然排序，后续页最多复用 10 秒快照；每服务实例最多缓存 8 个目录和 100,000 条目，首屏/主动刷新及本程序写入会失效。报表仍在筛选结果中做客户端分页，完整数据库分页尚未实现。下一阶段若继续性能工作，应先设计总数、完整筛选选项、稳定排序、数据库分页及旧服务端回退，再实施；未经明确发布授权不写线上。

兼容策略：报表新增可选 ReportFilter，旧客户端照常使用原接口，新客户端连接旧服务端仍做客户端筛选；新范围命令仅遇到“未知命令”时回退逐日查询，数据库错误/超时不回退。支持范围的新服务端在旧仓储上也可逐日聚合；Oracle 实现一次范围 SQL。协议版本与现有命令保持不变。

关键路径：

- `RemoteFiles.Client/Infrastructure/ClientServices.cs`、`ClientSession.cs`：依赖入口与生命周期。
- `RemoteFiles.Client/Reports/AnnotationReportViewModel.cs`、`IAnnotationReportQuery.cs`：报表状态和可替换数据边界。
- `RemoteFiles.Client/Reports/AnnotationReportWindow.xaml.cs`：控件、选择与文本复制；`AnnotationReportQuery.cs`：现有远程查询实现。
- `Shared/Browser/DirectoryNavigationState.cs`、`NgProgressViewModel.cs`：已有浏览器状态，优先复用。
- `Shared/RemoteBrowser.xaml.cs`：浏览器 UI 及操作编排。
- `Shared/ImageViewer.cs`：图片显示、缓存、预取和标注宿主。
- `Shared/Browser/BrowserOperationState.cs`：操作互斥与取消；`Shared/Viewers/ImageLoadingService.cs`：解码、缓存和预取。
- `Transfer.WindowTests/ClientServiceChecks.cs`：会话、DI、版本与关窗取消检查。
- `Transfer.WindowTests/AnnotationReportWindowChecks.cs`：报表筛选、统计、分页、选择与取消回归。
- `Transfer.WindowTests/ReportViewModelChecks.cs`、`ViewerStateChecks.cs`：新增无业务窗口状态行为检查，对应 `report-state`、`viewer-state` 分组。
- `Transfer.Core/Remote/DirectorySnapshotCache.cs`、`RemoteFileStore.cs`：目录快照和分页接入，命中仍执行路径检查，返回独立条目避免扩展回调改写缓存。
- `Transfer.Core/Remote/RemoteFileService.cs`：上传接收限制、暂存和持锁原子提交，目录失效，新范围命令。
- `Transfer.Core/Remote/AnnotationReportFilter.cs`：共享筛选、可选仓储边界和逐日兼容聚合。
- `Local/Annotations/OracleAnnotationSql.cs`、`OracleFailureAnalysisRepository.cs`：参数化筛选与按日期范围统计，未实连生产验证。
- `Transfer.SmokeTests/RemotePerformanceChecks.cs`：17 项 I/O 专项，命令 `dotnet run --project .\Transfer.SmokeTests -c Release --no-build -- --performance-only`，已纳入完整冒烟。

验证注意：图片悬停提示专项曾发生一次超时，没有修改悬停逻辑；串行图片专项、首轮和最终完整回归随后均通过。不要并行运行多个窗口回归进程，也不要把这次暂时未复现的现象写成已定位修复的产品缺陷。

## 发布与环境事实

- 2026-12-07 只读查询时，181、183 的 9599 服务均分发 2.2.0，文件名和 SHA-256 与本地当前包相同；182 无法连接，不能宣称它已同步。
- 处理更新弹窗反馈时只读核对，当前发布指针 `artifacts/publish/current-release.json` 已由用户另行创建的新版本切到 `artifacts/updates/2.2.1/manifest.json`。2.2.0 是前几阶段的历史状态，不要将指针改回旧版。未重新核实三台客户端分发版本是否全部相同，不能假定全部已发布。
- 项目/Release 版本已为 2.2.0，用户当时仍运行旧 VS Debug 进程 2.1.3；需要停止调试并重新构建才能加载新代码，不能擅自终止用户进程。
- 发布配置在 `RemoteFiles.Client/publishing.json`，不可随普通更新包分发，不要把本地配置、连接信息或凭证写入文档。
- 工作区保留多轮未提交修改；旧根目录文件删除与新功能目录未跟踪是已执行搬迁，不要当作文件丢失恢复。

## 可直接交给下一智能体的任务提示

> 你在 D:\Code\RPAFileTransfer 协作。先读 AGENTS.md、docs/NEXT_AGENT.md 和当前阶段计划，再检查 git status 与实际代码。只执行用户本轮指定阶段，保留全部已有改动。沿现有边界渐进重构，保证标注、616 路径、报表选择复制、取消和更新恢复能力不回退。先用明确场景验证问题，再改实现；按项目规则完成 Release、必要专项及较大改动的冒烟/完整 WPF 回归。未经授权不提交、推送、发布、不改线上、不终止用户程序。完成后更新阶段计划和本交接文档，汇报实际结果及限制。不要仅凭命名删除 Transfer 项目、Local 源码、JSON 回退、旧协议或 COM/WPF 回调；任何历史产物删除都先验证目标路径和当前发布依赖。
