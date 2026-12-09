# 按日期连续标注 Implementation Plan

> **For agentic workers:** Use superpowers:executing-plans，当前会话按任务执行；保留已有自适应标签高度修复，不提交、推送或发布。

**Goal:** 日期旁提供连续标注入口，在同一个窗口逐批提交导致 NG 的关键图片，提交成功才推进，并用主题强调色醒目标识当前批次。

**Architecture:** DayAnnotationSession 是无控件的单日队列/异步状态对象；BrowserAnnotationWorkflow 复用现有接口并传播取消，RemoteBrowser 负责连接身份与列表回写。ImageViewer 复用窗口外壳，安全替换批次图片、上下文和表单；ContinuousAnnotationBar 负责颜色提醒、跳过/重试/结束入口，普通单批流程保持原样。

**Tech Stack:** 既有 .NET 10/WPF、共享源码链接、既有标注与查询协议。

**Spec:** 2026-12-09 用户认可并授权执行的“日期连续标注”方案：每批提交一张关键图片即可，自动下一批；批次醒目颜色提醒。

## Global Constraints

- 只处理当前机台、选定日期，保持全前缀批次身份；已标注批次跳过，不自动跨日期。
- 当前工作区有标签自适应修复，保留；不读写本地发布配置、不停止用户进程、不打包或改线上。
- 普通单批提交/修改/撤销保持原行为；连续模式只在新提交成功后自动推进，修改/撤销停在当前批次。
- 提交失败保留当前草稿；下一批加载失败明确显示上一批已保存；重复点击、旧连接、卸载/关窗后的迟到结果不得写入新批次。
- 新批次重新加载历史、图片、归类/方案/备注，保留操作人；新图与批次信息准备完成前不允许提交。
- 复用主题 AccentSoftBrush/AccentBrush、SuccessBrush、DangerBrush，固定紧凑批次条，不仅依赖颜色区分；保留备注自适应和固定两行文件名。
- 不新增服务端命令或 SQL，兼容现有服务端。

## 文件和接口

- 新增 `Shared/Annotations/DayAnnotationSession.cs`：AnnotationBatchData、单日待办、当前批次/数据、完成/跳过计数、加载/错误/停止状态，AdvanceAsync、MarkSubmitted、SkipCurrent、Stop/Dispose；加载使用带 CT 的委托，状态不持有 Window。
- 新增 `Shared/Viewers/ContinuousAnnotationBar.cs`：批次/日期/进度提示条与动作事件，主题色及切批提亮，不处理 I/O。
- `Shared/ImageViewer.cs`：按批次替换图片和 AnnotationPanel；连续提交事件、切换遮罩、重试/跳过/结束；旧图片/缩略图请求取消并隔离，普通模式原路径保持。
- `Shared/Browser/BrowserAnnotationWorkflow.cs`：使用 AnnotationBatchData 返回既有加载结果，传播 CT，不把取消降级成读取失败。
- `Shared/Browser/NgOverviewView.xaml/.cs`：每日期“连续标注”按钮与携带日期/会话版本事件；全标注日期禁用按钮。
- `Shared/RemoteBrowser.xaml.cs`：创建单日会话、打开唯一窗口、成功即时回写、断线/换连接停止会话。
- `Transfer.WindowTests/DayAnnotationChecks.cs`：纯状态与真实窗口闭环，加入 continuous-annotation 分组和完整回归。

## Review Focus

1. 一个批次一张关键图的成功确认，不能被重复提交/超时误判为完成；下一批失败不能重复上一批写入。
2. 日期范围和完整批次前缀不能串；并发已被标注的批次进入前重新检查，历史读取失败不能当作未标注。
3. 换批时图片/表单/标题一致，旧请求及事件不污染新表单，窗口实例保持不变。
4. 关窗、跳过、连接变化、重试及加载后迟到故障有明确状态；有草稿时确认放弃，跳过不计入已完成。
5. 原单批修改/撤销与原列表回写、焦点、标签高度保持兼容；完成后停在单日总结，不自动跨天。

## Tasks

- [x] 增加 DayAnnotationSession 行为检查，观察失败，再实现队列、重试/取消及状态隔离。
- [x] 添加日期入口和颜色提醒组件，真实窗口验证同一实例跨批、表单清空、当日完成和失败重试。
- [x] 安全替换 ImageViewer 批次内容，复用字典与主图缓存，旧缩略图服务/表单取消释放。
- [x] 浏览器接入成功即时回写和连接变化停止；普通单批流程不变。
- [x] Release、完整冒烟、完整 WPF 串行回归，独立只读审查；更新 AGENTS/NEXT_AGENT 与实际结果。

## 执行记录

2026-12-09：用户已认可交互方案并授权实现。本轮不是继续通用架构拆分，不提交或发版。

- 新增状态检查后观察红灯：缺少 DayAnnotationSession/AnnotationBatchData 的编译错误（artifacts/day-annotation-red.log）；实现后状态专项通过。
- 真实窗口闭环覆盖日期入口、已标注跳过、同窗切批、完整前缀、失败保留草稿、目录失败立即重试、损坏首图阻止提交及重试、切批复制原文件/图像双格式、跳过保留操作人、不跨日期、再次开始处理剩余批次、断线停止。
- 初次窗口检查发现空目录重试命中十秒缓存，连续模式改为新读目录，未改变普通导航缓存。
- 独立审查发现外层 action 返回后清掉切批错误，已改为 action 前清空并新增损坏主图回归；同时修复构造函数复制闭包捕获首批数组和关窗后迟到刷新。
- 最终 Release 构建退出 0（0 警告、0 错误）、212 项完整冒烟退出 0、完整 WPF 回归退出 0；覆盖全部补充修复。证据 artifacts/day-annotation-build.log、day-annotation-smoke.log、day-annotation-windows.log。专项另有 day-annotation-ui.log。

- 本轮已完成，AGENTS 与 NEXT_AGENT 已更新；保留原备注自适应修复，无版本、协议、SQL、提交、推送或发布改动。

## 后续局部 UI 优化（2026-12-09）

用户根据截图要求减少顶部留白、按钮图标化及结束自动关闭。沿用既有 WPF 主题与矢量图标体系：单行批次栏、WarningBrush 琥珀色批次徽标、可截断机台日期信息、右侧完成数和操作图标。日期入口使用新绘制的文档/铅笔/前进图形，跳过用下一项，结束用退出。保持全部键盘、悬停与辅助名称。

自动结束在宿主 Advance 等待队列完成后触发，关闭前捕获总结与 Remaining；关闭后在主页显示状态和 Toast，不新增确认框。Remaining > 0 时用警告提示跳过及剩余数量，读取失败/断线不按完成自动关闭。

Release 构建通过（0 警告、0 错误），连续标注专项通过，证据 artifacts/continuous-annotation-polish.log；含图标、强调色、跳过后关窗提示和最终全部完成自动关闭的真实窗口检查。未提交或发布。

## 信息去重与图标简化（2026-12-09）

用户再次反馈截图中信息重复和图标复杂。日期连续标注入口简化为两个等大向右三角；连续模式机台/日期/批次只放批次栏，文件名只放居中标题并固定两行，完整共享目录放悬停。右侧信息卡仅保留当前图片位置、时间、状态和历史。普通单批保持原信息布局，备注九行自适应仍按实际可用高度计算。

实现通过 AnnotationPanel.UseExternalImageHeader 由窗口按显示模式控制；初始打开和每次换批都重新应用。标题栏固定 48 DIP，文件名固定 32 DIP。验证包含换批后新文件名与完整路径、隐藏重复字段和保留图片位置；普通单批专项核对原标题工具提示和卡片行为。

最终 Release 构建 0 警告/0 错误；continuous-annotation 和 annotation 两个窗口专项通过，分别记录在 artifacts/continuous-annotation-header.log、annotation-header-compat.log。未提交、推送或发版。

## 最新调整：恢复共用布局（2026-12-09）

用户撤回上一轮连续模式专属表头差异，要求普通和连续保持一致。产品仍只有 ImageViewer 一种查看/标注窗口；连续模式仅在同一实例内换批。移除额外顶部行和 UseExternalImageHeader，恢复两种模式共用 36 DIP 标题栏、40 DIP 状态栏及完整右侧信息卡（文件名两行）。

ContinuousAnnotationBar 作为 UI 组件仅提供顶部 ActionsView 与底部 StatusView：跳过/重试/结束插入原标题窗口按钮前，WindowChrome 明确允许点击；批次/进度放原底部中间区域。保留格式、尺寸、大小和缩放，连续模式隐藏坐标以留出提示空间。顶部目录和文件名随批次同步，不再特殊改变标题高度。

Release 构建通过（0 警告/0 错误）；连续标注窗口专项通过（artifacts/continuous-shared-window.log），包含真实打开相同尺寸的普通窗体对照表单位置、完整信息卡、换批路径和标题按钮点击设置、底部状态位置；普通标注专项通过（artifacts/annotation-shared-window.log）。没有改协议、版本、发布记录或线上文件，未提交/发版。

## 顶部批次与底部配色分工（2026-12-09）

用户补充：顶部按钮左侧需要琥珀色批次提醒，已标注/剩余需要颜色，但不希望上下重复。最终顶部仅显示当前批次徽标与操作按钮，底部仅显示绿色已标注、琥珀色剩余及上一批保存提示；机台日期与完整状态可悬停查看。不增加行高或修改表单位置。

顶部右列按工具实际宽度自适应，目录/文件名保留剩余空间并省略，避免 880 DIP 窄窗口重叠。跳过/结束按钮均 28 DIP，图形均使用 16 DIP 画布、相同 11×12 几何边界统一视觉大小。

最终 Release 构建通过（0 警告、0 错误）；continuous-annotation 窗口专项通过，证据 artifacts/continuous-caption-badge.log，覆盖窄窗口、配色分工、图标实际几何尺寸和原标注流程。未提交、推送或发布。

## 按钮尺寸微调（2026-12-09）

用户反馈图标仍偏大：按钮从 28 缩为 24 DIP，图标从 16 缩为 12 DIP；批次徽标从 26 缩为 22 DIP，文字从 12 缩为 11 DIP。标题栏高度及交互不变。仅执行 Release 构建，通过（0 警告/0 错误），未提交或发版。

## 标题视觉对齐与图标备选（2026-12-09）

用户询问标题各区域留白及徽标靠顶。先增加实际中心线检查，确认文字和按钮均为同一布局中心；为描边框进行视觉调整：徽标高度 22→20 DIP、上边距 2 DIP，约下移 1 DIP（允许 DPI 像素舍入），其余标题栏高度不变。Release 构建通过，continuous-annotation 专项通过，记录 artifacts/continuous-title-alignment.log。

另提供同风格图标对比 artifacts/annotation-icon-options.png：当前双三角、A 单播放、B 播放＋对勾、C 列表＋前进。保留当前产品图标，等待用户选择。没有提交或发布。

## 图标定稿（2026-12-09）

用户选择 C。已将连续标注入口替换为预览对应的“列表＋前进”矢量路径，保留尺寸、主题与悬停说明。Release 构建通过（0 警告、0 错误），未提交或发版。

## 发布前独立审查与最后 UI 精简（2026-12-09）

独立只读审查所有当前 Git 更改，未发现明确本轮引入问题。Release 构建、212 项完整冒烟通过；完整窗口首次 ViewerStateChecks.cs:122 既有关闭排队检查失败、串行复跑通过，未证明根因或已修复（artifacts/prepublish-* 日志）。

审查结束后，按用户随后请求移除顶部“当前批次”前缀、换批文字和信息卡标题；换批用无文字不定进度指示、失败仍保留错误与重试。底部完成/剩余改为有 ToolTip/Automation HelpText 的绿色勾选、琥珀时钟图标加数字。顶部号码与操作按钮共用琥珀细框，图标同色同尺寸，栏高不变。

最后这些 UI 变化再次 Release 构建通过（0 警告、0 错误），continuous-annotation 与 annotation 两项窗口专项退出 0，见 artifacts/continuous-icon-group.log、artifacts/annotation-icon-group.log。没有提交、推送或发布。

## 已完成日期隐藏入口（2026-12-09）

按用户截图反馈，对日期 IsComplete 绑定 Visibility.Collapsed，全部标完后不显示灰色连续标注按钮，有待标注批次时保留。复用现有属性变更通知，未改队列逻辑。Release 构建通过（0 警告/0 错误），未提交或发版。

## 图片位置与时间同行（2026-12-09）

按用户要求，将“第 X / Y 张”移到时间右侧，状态仍在最右；取消顶部独立序号行。三列布局中时间可省略并提供完整 ToolTip，序号和状态保留。Release 构建通过（0 警告/0 错误），未提交或发版。

## 信息卡位置定稿（2026-12-09）

按最新截图，状态/历史入口移到第一行右侧，与左侧批次信息同行；图片位置留在底行最右，时间在左。文件名仍固定两行。Release 构建通过（0 警告/0 错误），未提交或发版。

## 信息卡数字与状态图标（2026-12-09）

按用户截图：仅显示层去掉“批次”，图片序号 X / Y 去掉“第/张”，完整原说明保留 ToolTip。标注状态改为图标并保留原自动化名称及历史点击：绿色勾选已标注、琥珀时钟未标注、蓝色重试形状写入中、红色感叹号状态未知；禁用状态也可悬停查看文字。Context.BatchSummary 原始语义和批次身份不变。

Release 构建通过（0 警告/0 错误）；连续标注专项通过，普通标注专项复跑通过。普通专项一次失败于未修改的已标注图片筛选检查，原因未确认，保留日志；未修改筛选实现或其断言。日志 artifacts/continuous-status-icons.log、annotation-status-icons.log、annotation-status-icons-retry.log。未提交、推送或发布。

## 批次级状态与圆形入口备选（2026-12-09）

修复信息卡状态误用当前图片历史的问题：Context 汇总是否有任何图片历史，经 ViewModel 暴露，图标按批次变绿；当前图片的编辑/撤销/历史行为保持独立。真实窗口检查先复现失败，再验证有一张标注时切到其他未标图片仍为绿、保持提交按钮、删除最后一张后重新打开为琥珀。Release 构建、annotation、continuous-annotation 专项均通过，证据 artifacts/batch-status-{red,green}.log、continuous-batch-status.log。

用户随后询问圆形彩色入口，提供新一组备选预览 artifacts/annotation-round-icon-options.png（A 圆形前进推荐、B 圆形播放、C 圆形铅笔），等待选择，未替换现有产品图标。

## 圆形图标定稿（2026-12-09）

用户选择新圆形方案 A，已将日期连续标注入口改为 UpdateBrush 蓝色实心圆＋白色向右箭头，保留现有尺寸、ToolTip、自动化名称及完成日期隐藏逻辑。同步更新既有图标结构断言。Release 构建通过（0 警告/0 错误），未提交或发版。

## 圆形方案 C 试用（2026-12-09）

用户要求换 C 对比，已将圆内前进箭头换成白色铅笔，其他外观和行为不变。Release 构建通过（0 警告/0 错误），未提交或发版。

## 日期进度合并为操作入口（2026-12-09）

用户最终要求去掉独立圆形图标，把“圆点＋12/13”本身作为操作入口。将原进度 Border 改为保持尺寸/配色的 Button，复用 ContinuousDay_Click；未完成可点击继续，完成保留绿色计数与原透明度但不启动，撤销后恢复。Click.Handled 避免日期展开折叠事件串行触发，日期文字和箭头保持原功能。删除本轮不再使用的独立图标几何资源。

验证 Release 构建通过（0 警告/0 错误），ng-overview、continuous-annotation 两项窗口专项通过，见 artifacts/ng-progress-entry.log、continuous-progress-entry.log。没有提交、推送或发布。

## 进度入口中的图标显性化（2026-12-09）

按用户澄清，未完成日期将灰色圆点直接替换为蓝色圆形白色铅笔，仍与进度数字组成同一个入口；全部完成继续显示绿色对勾，不额外放独立按钮。Release 构建通过，ng-overview 专项验证蓝/绿模板切换与原点击、完成、撤销行为通过（artifacts/ng-integrated-icon.log）。未提交或发版。

## 琥珀色入口与新备选（2026-12-09）

按用户要求把集成入口改为 WarningBrush 琥珀色，笔画使用 SurfaceBrush 适配明暗主题；完成绿色保持不变。提供 A 圆形双前进、B 圆形播放、C 叠图＋前进的进度样式预览 artifacts/annotation-amber-icon-options.png，等待选择，当前产品仍为铅笔。Release 构建和 ng-overview 专项通过（artifacts/ng-amber-entry.log），未提交或发版。

## 日期旁无文字紧凑入口定稿（2026-12-09）

用户接受位置建议但不要文字：日期右侧使用琥珀圆形播放图标＋完成数/总数，增加琥珀细边与悬停底色，ToolTip 提示继续标注，不额外显示操作文案。全部完成切绿色对勾及数字、去边框、只读。原点击与日期展开隔离不变。Release 构建和 ng-overview 专项通过（artifacts/ng-compact-entry.log），未提交或发版。

## 去入口外框并统一明暗主题动作色（2026-12-09）

按用户截图删除日期进度按钮外框，保留悬停和点击。色差源于浅色浏览器/深色查看器原通用 WarningBrush 色值不同；新增同值 AnnotationActionBrush 与对比文字色，统一日期入口图标和查看器顶部批次操作。计数使用中性色，通用状态警告色不改。Release 构建、ng-overview、continuous-annotation 专项通过（artifacts/ng-unified-amber.log、continuous-unified-amber.log），未提交或发版。

## 批次卡片原型 A 落地（2026-12-09）

用户明确要求先出原型、再选择推荐的 A。暂停期间只在 artifacts 绘制了整体 A/B/C 和批次卡片 A/B/C；现授权落实批次卡片 A：浅底细边框、常规 96 DIP 宽/32 DIP 高、间距 8 DIP、状态仅图标着色，悬停和焦点选中统一淡蓝，选中加粗并显示细边，保留键盘可见焦点和业务事件。超长编号自动扩展且不使用省略号，完整批次身份及右键复制保留。

此前白色播放箭头、NG 未标注圆点同色已于用户暂停前写入，本轮保留；未擅自应用整体原型 B/C 或其他布局。Release 构建通过（0 警告/0 错误），ng-overview 和 continuous-annotation 专项通过（artifacts/ng-batch-cards-a.log、continuous-batch-cards-a.log）。未提交、推送或发版。

## 批次卡片恢复紧凑宽度（2026-12-09）

用户反馈等宽过宽，恢复最小宽 50 DIP、水平内边距 6 DIP、图标间距 4 DIP、横向间隔 6 DIP 的内容自适应宽度；保留其余 A 样式和完整编号。用户明确不要窗口测试，仅 Release 构建通过（0 警告/0 错误）。未提交或发布。

## 批次字重恢复（2026-12-09）

按用户要求，批次号恢复 12 DIP / SemiBold，焦点状态不再额外改变字重。仅 Release 构建通过，未运行窗口测试，未提交或发布。

## 总览页半粗体试用（2026-12-09）

用户要求总览所有字体用半粗体看效果，已在该组件内统一 SemiBold，包含日期输入、按钮、筛选、日期/批次、计数及消息，字号颜色保持原样。Release 构建通过，未运行窗口测试、未提交或发布。
