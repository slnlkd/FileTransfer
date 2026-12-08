# 下一个智能体交接

最后更新：2026-12-08，用户明确本轮重构暂时结束，授权将全部源码、测试和文档改动统一提交并推送；不要自动开始下一阶段。第五、八阶段、收尾及第九阶段均完成，九行标签调整也已完成。第九阶段的 Release、212 项冒烟和完整 WPF 回归通过；最后九行布局按用户要求未重跑构建/测试。第六、七阶段仍跳过。先读根目录 [AGENTS.md](../AGENTS.md)，再读本文、[路线文档](REFACTORING_ROADMAP.md)及[第九阶段计划](superpowers/plans/2026-12-08-stage-9-ng-overview-component.md)，检查实际 Git 状态与源码。

## 用户目标与本轮授权

目标为稳定性、减少缺陷、性能、可读性及适度扩展，按阶段执行并汇报。用户将重点明确为“大类职责拆分”，第九阶段 RemoteBrowser 的 NG 组件拆分已完成。用户随后要求结束本轮重构并提交、推送全部 Git 改动；这不包含应用发版、线上部署或下一阶段实施，后续等待新指令。

最新局部请求为在八行基础上再增加一行可见备注标签。Shared/Annotations/AnnotationPanel.cs 的标签滚动区由 256 增至 288 DIP，约九行；备注输入框、筛选栏和操作人顺序保持原布局。长期规则及现有窗口检查已同步，用户明确要求本次不测试，未运行构建或测试。

## Git 与工作区

- 前四阶段及更新确认窗修复已在 `94f3db2bac6bf6caaa4871dcc38dafeac4691d9a` 提交并推送 main。
- 第五、八阶段、收尾、第九阶段及九行标签调整统一纳入本次提交，含新 helper、服务、状态类、组件 XAML 和测试文件。实际提交编号及推送状态以 git log、git status 和远端核对为准；不要恢复旧代码覆盖重构。
- 已执行 `git rm --cached -- RemoteFiles.Client/publishing.json`，所以索引中显示删除；本机文件仍在，项目可见，.gitignore 已忽略，配置及示例均不分发。不要重新将本地配置加入提交，不输出其内容。
- 用户已授权本轮提交和推送；本次不额外运行构建或测试，不创建应用版本标签，不打包部署。使用逐项提交清单，禁止 git add .，不将现场配置、产物和临时文件加入提交。

## 已完成阶段

1. 目录按 Publishing、Reports、Updates、Controls、Settings、Diagnostics 归组，保留共享资源和运行路径兼容。
2. 第一阶段清理失效画图分支、两个无调用方法及 28 个旧产物目录，释放约 3.84 GiB；保留四个应用、Local 正式源码、JSON 回退、旧协议及 COM 回调。
3. 第二阶段引入 ClientServices 构造函数注入与 ClientSession 连接/取消生命周期。重连、关窗、未完成握手与迟到结果有检查；标题及更新读取自身程序集。
4. 第三阶段抽取报表 ViewModel、浏览器操作互斥状态和图片解码/LRU/预取服务，失败保留结果，隔离旧请求。
5. 第四阶段增加有界目录快照，上传接收/哈希移出全局写锁、提交持锁复验；可选筛选下推 Oracle，范围统计按机台、日期、完整批次关联，旧服务端仅明确未知命令才逐日回退。
6. 第五阶段发布说明收口：根据实际 staged/unstaged/untracked 更改与重命名归纳功能摘要，不列源码清单。草稿必须首行 `适用版本: <本次三段版本号>`，匹配后使用正文；无版本或其他版本草稿不自动带入。干净仓库仍回退最近提交。配置停止索引跟踪。
7. 第八阶段抽离 ImageNavigationState、ImageZoomState、ImageThumbnailService、ImageClipboardHelper、ImageViewerTemplates、ImageViewerChrome、ImageAnnotationSidebar、PathBreadcrumbHelper、RemoteTreeHelper、BrowserMenuHelper，并拆分 RemoteWindowChecks.Helpers.cs。
8. 本轮收尾修复缩略图加载中关闭的 ObjectDisposedException：先取消，所有活动/排队任务退出后释放信号量和令牌源，迟到结果/异常不回填缓存。缩放计算/解析/格式化实际接入窗口，删除重复缩略图方法；侧栏由大量回调工厂改为视图组件和事件，主窗口继续负责确认与导航。
9. 第九阶段从 RemoteBrowser 拆出 NgOverviewView：日期、筛选、计数、批次卡片/菜单、展开滚动与焦点、局部样式及 XAML 均由组件负责；复用已有 NgProgressViewModel。宿主通过事件处理查询/返回/打开/复制，保留连接及导航身份检查。组件每实例独立筛选组，旧会话菜单无效，卸载取消查询并拒绝迟到结果。新 XAML 两端链接，内部控件保留自己的 NameScope。

对应历史与实施细节见路线文档中的各阶段计划。阶段当时的“未提交”“回归未执行”等表述不能替代本文的最新状态。

## 当前版本与交付事实

- 客户端源码基线仍为 2.2.0，发布构建可以覆盖版本；此前收尾时本地发布记录指向 `artifacts/updates/2.2.2/manifest.json`，当时核对清单哈希与指针一致。第九阶段未修改版本、发布记录或既有包，也未重新核查线上分发。
- 不把源码基线与发布构建混为一谈。发布脚本验证实际程序集等于目标清单版本；窗口和更新判断读取实际运行程序集。旧程序需要完成升级并重启才能获得新代码，不能停止用户 VS 调试进程。
- 当前包的 ZIP 内容及三台服务器状态本轮未逐一重新核验，不能宣称都已同步或包内包含此次修复；本轮没有生成更新包。
- 服务端交付版本 1.6.22，包为 `artifacts/packages/FileTransfer.Server-1.6.22-win-x64.zip`，约 65.0 MiB。交付时核对自包含运行时、Oracle 驱动、409 个文件及 SHA-256，排除现场配置、updates、Logs，用户反馈已手动更新；没有本轮逐台运行版本证据。
- 手动替换仍需停服、备份后覆盖程序文件，不清空现场目录；完整交付校验信息见路线文档。
- 历史上曾观察到部分服务器离线及旧客户端 2.1.5，不能沿用为当前状态，也不能据此删除兼容入口。

## 本轮验证证据

九行备注标签高度调整按用户要求未运行构建或测试，未提交或发版。此前八行版本的 Release 构建和 annotation 专项曾通过，日志 `artifacts/remark-tags-height-annotation.log`，不能视为九行版本的验证。下面为此前第九阶段的验证记录。

2026-12-08 第九阶段实际执行：

- Release 全解决方案构建通过，0 警告、0 错误，含远程客户端/服务端新组件 Page 及共享代码编译。
- 独立 `ng-overview`、`annotation`、`interaction` 专项通过；新专项先观察组件缺失失败，再验证实际日期/筛选/计数、完整批次请求、旧菜单、多实例、卸载取消行为。
- 212 项完整冒烟通过：`artifacts/stage-9-smoke.log`。
- 完整 WPF 回归退出码 0：`artifacts/stage-9-wpf.log`，包含新组件及原有 NG 标注、复制、跨日定位、普通关窗、容器复用和服务端共用表单。
- 独立只读审查未发现确凿值得修复的问题；git diff --check、新文件空白及文档链接检查通过。窗口测试串行运行。

此前收尾代码的历史验证（不要代替后续新修改的验证）：

- `dotnet build .\FileTransfer.sln -c Release -v quiet`：通过，0 警告、0 错误；包含共享代码两端编译。
- `dotnet run --project .\Transfer.SmokeTests -c Release --no-build`：212 项通过，日志 `artifacts/closeout-smoke.log`。
- `dotnet run --project .\Transfer.WindowTests -c Release --no-build`：完整回归通过，退出码 0，日志 `artifacts/closeout-wpf.log`。覆盖发布说明、缩略图关闭、窗口缩放输入与非法值恢复、过滤/导航、图像和原文件复制等。
- `viewer-state`、`client-services` 专项先观察新增失败，再修复并通过；红/绿日志在 `artifacts/closeout-*-red.log`、`closeout-*-green.log`。测试临时 Git 仓库只读对象清理已修正。
- 独立只读静态审查未发现新的确凿问题；git diff --check 通过。窗口回归串行运行。

以上不是生产压测或线上部署证据。没有生产 Oracle 执行计划、真实数据总数及大范围性能基线；第六、七阶段未实施。图片悬停历史上曾一次超时，后续专项/完整回归通过，没有根因证据，不能写成已定位修复。

早期失败测试的一个临时 Git 仓库/日志目录仍在测试 bin 输出下，清理被自动审批策略拦截；具体路径见收尾计划。它不在 Git 提交范围，不影响最终回归；后续成功测试自身的暂存清理已恢复正常。

## 仍需明确的边界

- 渐进式 MVVM，并非全项目全面 MVVM。View 保留控件、焦点、鼠标、主题和原生同步回调；不要按文件行数机械拆分或增加空接口。
- NG 进度视图与样式已独立，宿主不再直接引用其日期/计数/列表控件；后续 UI 修改在 NgOverviewView 内完成。批次事件包含会话版本，不能恢复旧连接菜单执行；目录树及文件操作仍留在宿主，尚未继续拆分。
- 缩略图及图片状态由 UI 上下文串行调用；解码在线程池，回到 UI 后更新缓存及绑定对象。
- 目录首屏仍完整枚举和自然排序；后续页最多复用 10 秒快照，上限 8 个目录/100,000 条目，首屏/刷新新读，写操作失效，命中仍校验路径。
- 上传最多 3 路接收，提交锁内重新校验并原子替换；其他长写操作未全部优化。
- 报表仍在筛选结果中客户端分页，数据库原生分页未实现。不要恢复客户端扫描共享目录，也不要把数据库错误/超时吞成兼容回退。
- 自动发布摘要只归纳变更涉及的功能区域，不会推断具体缺陷和修复效果；精确说明使用版本绑定草稿，在发布窗口核对。不能复制陈旧历史说明冒充本轮更改。
- 当前包重开继续复用，只有明确创建新版本才构建；同版本不得换不同内容。

## 关键路径

- `RemoteFiles.Client/Infrastructure/ClientServices.cs`、`ClientSession.cs`：依赖入口与生命周期。
- `RemoteFiles.Client/Reports/AnnotationReportViewModel.cs`、`IAnnotationReportQuery.cs`、`AnnotationReportQuery.cs`：报表状态与查询边界。
- `RemoteFiles.Client/Reports/AnnotationReportWindow.xaml.cs`：控件、行选择与局部文字复制。
- `RemoteFiles.Client/Updates/UpdateConfirmationWindow.cs`：固定尺寸、正文滚动、摘要和按钮固定。
- `RemoteFiles.Client/Publishing/LocalReleaseBuilder.cs`、`LocalReleaseSession.cs`：版本、草稿/摘要、构建及不可变发布记录。
- `Shared/ImageViewer.cs`、`Shared/Viewers/`：导航/缩放、缩略图生命周期、图片读取与视图组件；图片复制保留双格式。
- `Shared/RemoteBrowser.xaml.cs`、`Shared/Browser/`：浏览器编排、既有导航/NG 状态与树、路径、菜单视图辅助。
- `Shared/Browser/NgOverviewView.xaml/.xaml.cs`、`NgProgressViewModel.cs`：独立 NG 控件/样式、事件和原有查询状态；宿主调用组件的 Render/ResetResult/FocusBatchAsync。
- `Transfer.Core/Remote/DirectorySnapshotCache.cs`、`RemoteFileStore.cs`、`RemoteFileService.cs`：快照、上传接收和提交、范围命令。
- `Transfer.Core/Remote/AnnotationReportFilter.cs`、`Local/Annotations/OracleAnnotationSql.cs`、`OracleFailureAnalysisRepository.cs`：共享筛选、仓储边界及参数化 SQL。
- `Transfer.WindowTests/ClientServiceChecks.cs`、`ViewerStateChecks.cs`、`ImageViewerWindowChecks.cs`、`AnnotationWindowChecks.cs`：本轮及相关交互回归。
- `Transfer.WindowTests/NgOverviewViewChecks.cs`：独立组件行为，`ng-overview` 分组；宿主集成测试使用 NgPart 从子 NameScope 查找内部控件。
- `Transfer.SmokeTests/RemotePerformanceChecks.cs`：17 项 I/O 专项，已纳入完整冒烟。

## 可直接交给下一智能体的提示

> 在 D:\Code\RPAFileTransfer 协作，先读 AGENTS.md、docs/NEXT_AGENT.md、docs/REFACTORING_ROADMAP.md 和当前阶段计划，再检查 Git 状态及实际代码。第五、八阶段收尾及第九阶段 NG 组件拆分完成，六、七阶段未执行，只做用户本轮授权的工作。保留未提交重构及本地配置；publishing.json 索引删除是停止跟踪，不要重新添加。NG 组件自有控件和 NameScope，复用已有模型，以带会话身份的事件交给宿主，不恢复主类跨层访问。遵守完整批次、616 兼容、报表复制、取消隔离及更新恢复边界，不能仅凭命名删除四个应用、Local 源码、JSON 回退或 COM/WPF 回调。先复现场景再修改，按范围执行实际验证并更新计划/交接。未经授权不提交、推送、发布、不改线上、不终止用户程序。历史包和测试结果不是当前运行事实，同版本包不能被重新构建覆盖，任何清理先验证绝对路径与当前发布依赖。
