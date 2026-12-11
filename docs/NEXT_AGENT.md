# 下一个智能体交接

## Git 检查点：发布说明生成（2026-12-11）

- 用户已授权将本轮发布说明生成器、源码基线元数据、回归检查及 2.3.0 版本草稿提交为一个本地 Git 版本，未授权推送或发布。下方“未提交”是实施过程的历史状态，本次提交以 Git 日志为准。本地配置、构建日志与既有更新包不纳入提交。
- 功能最终验证为此前完整冒烟 225 项及完整 WPF 回归通过；后续局部错误提示和 2.3 归一化检查的 Release 构建、client-services 专项通过。提交前重新执行 Release 构建，日志 `artifacts/release-notes-precommit-build.log`；没有重新运行窗口回归或生成更新包。

## 最新发布阻塞修复（2026-12-11）：2.3 草稿版本匹配

- 用户输入的新版本为 `2.3`，构建入口规范化为 `2.3.0`；原草稿仍绑定 `2.2.13`，没有被采用，随后因工作区含无法可靠归纳的代码变更中止。已核对并将同一正文首行改为 `适用版本: 2.3.0`，用户当前失败窗口可直接重试，生成器每次都会重读草稿；没有执行打包或更新现有清单。
- 生成器错误提示补充本次规范化版本、当前草稿版本及可直接照用的正确首行，替代含糊的“本次版本号”。这部分代码需要新构建生效；匹配草稿的文件修复无需重启当前程序。保留对未知代码不编造修复效果的判断，未取消版本隔离。
- 最新 Release 全解决方案构建通过，0 警告/0 错误（`artifacts/release-notes-version-build.log`）；client-services 专项验证 `2.3` -> `2.3.0`、匹配草稿及错误版本提示（`artifacts/release-notes-version-window.log`）。未提交、推送或发布。

## 最新实现（2026-12-11）：按实际改动生成发布说明

- 用户授权修改自动生成逻辑。`LocalReleaseBuilder.GenerateNotesAsync` 入口改为调用 `Publishing/ReleaseNotesGenerator.cs`，删除文件路径分类套话。匹配本次版本的草稿优先且干净仓库也有效；没有匹配草稿时取前包干净 sourceCommit 至 HEAD 的实际提交标题/Release-Note 正文，只涉及测试、文档、配置的提交过滤。旧包无源码基线或前包为脏状态时仅回退最近提交，不向更早历史挖出旧功能。
- 未提交改动仅从真实 XAML 控件新增/删除提取入口事实，并比较完整 XML 确认没有其他残留变化；补辅助名称、改名、未知代码变化会明确要求填写匹配版本草稿，不再编造修复效果。暂存重命名及未暂存相同内容搬迁不作为功能；合并提交的产品改动采用 Release-Note，缺少明确摘要时要求草稿。
- `Local/publish-update.ps1` 为新包附加可选 sourceCommit/sourceDirty，不改旧包或服务端协议。仅验证脚本语法及实际 HEAD/dirty 片段，没有执行发布打包；2.2.12 清单与指针哈希仍一致。2.2.13 草稿保留并补充说明逻辑改进。运行中的旧客户端须加载新构建才能使用新生成器，旧发布窗不会自动刷新已有包内容。
- 计划及验证记录：[按实际改动生成说明](superpowers/plans/2026-12-11-actual-release-notes.md)。本轮未提交、推送或发布。
- 最终验证：Release 全解决方案构建通过，0 警告/0 错误（`artifacts/actual-notes-build.log`）；client-services 专项退出 0（`artifacts/actual-notes-client-services.log`）；审查问题修复后完整冒烟 225 项通过（`artifacts/actual-notes-smoke.log`）、完整 WPF 回归退出 0（`artifacts/actual-notes-windows.log`）。纯搬迁、辅助名称补充/混合未知改动、合并正文均已增加真实 Git 用例；未做线上发布或完整自包含打包验证。

## 最新发布说明排查（2026-12-11）

- 用户反馈 2.2.12 更新说明不准确。实查 current-release 已引用 2.2.12，manifest.notes 与截图一致，为路径分类生成的通用摘要；本地草稿仍绑定 2.2.10，未被该版本采用。当前已打包说明重开继续复用，不自动重新生成。
- 已按实际提交改动将 `Local/release-notes.txt` 准备为 `适用版本: 2.2.13`，正文包括 RecipeNo 反向筛选、重复导出去重和计数、连续标注像素坐标及空白提示/图标修复。未修改 2.2.12 的 manifest、ZIP 或发布指针，未生成新版本或操作服务器。
- 注意现有 GenerateNotesAsync 仅在 Git 有改动时采用匹配版本草稿；干净仓库仍回退最近提交标题。本轮仅修正文草稿和记录，未改发布流程代码、未运行构建。下一次创建新版本前核对预览，不将当前旧包摘要当成新说明。

## Git 检查点（2026-12-11）

- 用户已授权将当前功能改动提交为一个本地 Git 版本，包含 NG 导出去重及空白提示修复、RecipeNo 反向筛选与图标尺寸、连续标注像素坐标及分隔线，以及对应回归与交接。未授权推送或发布。下方各迭代的“未提交”描述是实施时的历史状态，当前提交以 Git 日志为准。
- 提交前重新执行 Release 全解决方案构建通过，0 警告、0 错误（`artifacts/git-checkpoint-20261211-build.log`）。此前 RecipeNo 最终 ng-export 专项通过，此后代码仅缩小两个图标并已构建通过；本次提交操作未重跑窗口回归。现场白底问题仍仅分析、未修复。配置及 artifacts 不纳入提交。

## 最新功能（2026-12-11）：RecipeNo 反向筛选

- 用户后续要求缩小 RecipeNo 内的两个符号，清除图标由 9 改为 7 DIP，`≠` 图标由 13 改为 10 DIP，保留 22 DIP 点击区域。Release 全解决方案构建通过，0 警告/0 错误（`artifacts/recipe-icons-size-build.log`），未运行本次窗口专项，未发布。
- 用户确认并授权实施 RecipeNo 输入框内的 `≠` 图标开关。灰色默认包含匹配，选中使用 AnnotationActionBrush 琥珀色并排除包含输入内容的记录，忽略大小写、自动查询；空白输入禁用并清除选中，重置关闭模式。清除按钮和开关并排，不增加布局行。
- 窗口向 ViewModel.QueryAsync 传入可选 excludeRecipe 参数，仍在客户端筛选后按原批次身份去重，无服务端/SQL/协议修改。空 Recipe 在反向筛选中保留，仅有空 Recipe 的批次导出至原无 Recipe 目录，避免漏图。计划及结果见 [实施记录](superpowers/plans/2026-12-11-recipe-exclusion.md)。
- 独立审查指出同批混合空 Recipe 与 R2 时也应保留无 Recipe 目录，已补充红灯用例并修复：反向模式保留空 Recipe 标记，导出时映射为原目录，不计入非空 Recipe 名称数。最终构建和专项已在该修复后重新执行通过。
- 实际验证：先观察缺失开关失败（`artifacts/recipe-exclusion-red.log`），随后 Release 全解决方案构建通过，0 警告/0 错误（`artifacts/recipe-exclusion-build.log`），ng-export 专项退出 0（`artifacts/recipe-exclusion-window.log`）。覆盖客户端正反匹配、大小写、空白、多 Recipe 同批、实际导出文件，以及窗口切换查询与重置。未验证现场 Oracle 数据；未生成新包、提交、推送或发布，保留此前未提交更改。

## 最新排查（2026-12-11）：标注窗口大片白底与控件缺失

- 本轮用户仅要求分析截图，未授权修复或发布。截图中主图、下拉选择、备注标签及底部状态栏可见，但窗口大面积白底，左侧列表文字、右侧信息卡及下方表单等未显示。
- 用户补充：现场版本 2.2.11、屏幕 1920×1080，正常打开即异常，没有最大化操作。系统缩放比例、是否每次发生及重开/手动调整尺寸能否恢复尚未确认。本地存在 2.2.11 发布清单及 ZIP，本轮仅检查清单，未核对包内代码或现场 DLL。当前源码首次打开按 WorkArea 的 90% 计算尺寸、上限 1440×900 DIP，未发现首次打开主动变白的逻辑；不能据物理分辨率直接认定 DPI 无关。
- 静态核对：`ImageViewer.UseDarkTheme` 加载局部深色资源，构造函数显式设置深色 Background；左侧 ImageAnnotationSidebar、右侧 AnnotationPanel 及信息卡分别设置背景。ThemeManager 仅处理资源和原生标题栏，没有找到将该窗口整体改白的路径。本轮 ImageViewer 未提交差异仅为连续模式底部坐标与分隔线，不能解释截图中跨区域缺失。
- 当前优先假设为局部绘制/合成异常，现场旧版本或不同构建也需核对；尚未复现，不能认定显卡、DPI 或远程桌面为根因。普通备注高度不足无法单独解释顶部和左栏同时消失。待用户补充实际运行版本、触发动作、还原/重开是否恢复及显示环境；必要时以独立测试客户端的软件渲染对照定位，不先修改全局注册表或正式程序。
- 本轮仅检查截图、源码、Git 差异及官方 WPF 排障资料，更新本交接；未修改业务代码、未运行构建/窗口测试、未操作运行中程序或线上文件。

## 最新局部修复（2026-12-11）：空目录悬停

- 用户截图中 NG 导出窗口底部仍有空白小提示。`DestinationBox.ToolTip` 直接绑定空的 Text，仍会创建空字符串提示；已在目录框样式中按 Text 为空禁用 ToolTipService，填写路径后自动恢复提示，保留既有状态提示修复。
- Release 全解决方案构建通过，0 警告、0 错误（`artifacts/ng-export-empty-directory-tooltip-build.log`）；`--suite ng-export` 专项退出 0（`artifacts/ng-export-empty-directory-tooltip-window.log`），包含去重、查询及已有状态提示检查。专项未模拟鼠标悬停空目录框，不作为该现场视觉已确认的证据。未提交、推送或发布。

## 最新局部修复（2026-12-11）：连续标注像素坐标

- 后续按用户截图收紧坐标与进度间距：连续模式坐标改为内容自适应宽度，尾部复用其他信息项的 1 DIP 竖线及左右 8 DIP 间距，移除进度本身额外的 10 DIP 左边距。Release 全解决方案构建通过，0 警告、0 错误（`artifacts/continuous-pixel-spacing-build.log`）；未运行窗口回归、未发布。
- 用户反馈连续标注左下角像素坐标消失。根因是 `Shared/ImageViewer.cs` 的 `EnableContinuousAnnotation` 显式折叠 `pixelPosition`，为批次提示让位；已移除该隐藏逻辑，复用普通模式的坐标显示及鼠标更新，保留原状态栏中的连续进度和缩放控件。
- 实际验证：Release 全解决方案构建通过，0 警告、0 错误（`artifacts/continuous-pixel-build.log`）；未运行窗口回归或验证现场运行程序。未提交、推送或发布，已有程序需加载新构建后才有本次修改。保留此前 NG 导出未提交更改。

最后更新：2026-12-10。本轮修复 NG 导出重复图片、重复导出计数及状态悬停空白小条，已完成本地验证，尚未提交、推送或发布。当前本地发布指针实查为 2.2.10，不能覆盖已有同版本包。先读根目录 [AGENTS.md](../AGENTS.md)、本文和[图片导出计划](superpowers/plans/2026-12-10-ng-image-export.md)，再核对实际 Git 状态。下方旧迭代中的发布版本、授权和验证记录不代表本轮状态。

## 最新修复：NG 导出去重与悬停

- 用户随后要求测试客户端，已生成独立自包含目录 `%LOCALAPPDATA%/RPAFileTransfer-NG-Test-20261210-dedup`，入口 `FileTransfer.Client.exe`。测试构建参数为 `2.2.11-dedup-test`、程序集 `2.2.11.0`，不修改源码 Version 或正式发布记录。publish 退出 0（`artifacts/ng-export-dedup-test-publish.log`），408 个文件约 141.3 MiB，发布 DLL 与本次 win-x64 构建哈希一致；服务器配置保留、发布入口关闭，EXE/DLL 未见低完整性标签。本地源配置和 2.2.10 发布指针哈希未变。未启动测试客户端、未覆盖已有程序，待用户测试。
- 用户目录 `D:/NG/20261209_616/高倍` 实查 1869 个文件、926 种 SHA-256 内容，多出 943 份副本；示例原文件及 `_2` 完全一致。旧逻辑遇同名就加序号。客户端现规范化来源下载项，并先下载到暂存文件，对原名及序号文件比较长度和 SHA-256；相同跳过、不同保留序号，不覆盖已有文件。序号空缺仍可识别已有内容，Recipe 目录独立；结果显示保存数与相同图片跳过数，全部跳过也保留打开目录入口。
- 红框小条已在真实 WPF 弹出层复现为空白 ToolTip（宽约 14.67 DIP）。原因是提示内容在弹出层直接用 ElementName 引用窗口控件。现于状态框的 AutomationProperties.HelpText 内组装状态、当前图片和目录，通过显式 ToolTip 的 PlacementTarget 读取；专项确认弹出及换图时文案正常更新。
- 本轮最终验证：Release 全解决方案构建 0 警告/0 错误（`artifacts/ng-export-dedup-build.log`）；完整冒烟 225 项通过（`artifacts/ng-export-dedup-smoke.log`）；ng-export 专项通过（`artifacts/ng-export-dedup-green.log`）；完整 WPF 回归退出 0（`artifacts/ng-export-dedup-windows.log`）。先观察内容去重失败及空白悬停失败，再修复通过。新增 `Transfer.WindowTests/NgImageExportChecks.cs` 使用本地真实 TCP 服务覆盖同名同内容、同名异图、重复导出、序号空缺、Recipe 隔离、开始下载前取消和暂存清理；不能宣称该新增用例覆盖了传输或哈希计算中途取消。只读审查未发现确定缺陷，未验证本轮真实 Oracle/三台服务器现场导出。
- 未删除、移动或改写上述用户导出目录的图片，旧重复副本仍在。仅客户端修复，服务端协议、部署包、版本及发布记录未变，当前运行程序不会自动获得源码修复。没有本轮提交、推送、发布或终止用户程序的授权。

## 此前迭代记录（历史状态与授权）

2026-12-10 提交前收尾：用户授权将本轮全部更改提交 Git，发布客户端由用户执行。独立只读审查未发现确定阻断缺陷。Release 全解决方案构建通过（0 警告/0 错误，`artifacts/ng-export-precommit-build.log`），完整冒烟 225 项通过（`artifacts/ng-export-precommit-smoke.log`），完整 WPF 回归最终退出 0（`artifacts/ng-export-precommit-windows-final.log`，包含新增 ng-export 专项）。完整窗口首跑在 AnnotationWindowChecks:575 的旧圆点模板断言失败，已按此前 HEAD 中实际时钟/勾 Path 图标修正断言，不改 UI，保留批次卡片状态检查；日志 `artifacts/ng-export-precommit-windows.log`。真实 Oracle、跨来源清单/下载、Recipe 路径及导出取消仍不能宣称已通过现场验证。发布草稿改为匹配 2.2.10 并更新最终功能描述；干净 Git 状态下现有发布逻辑仍回退最近提交标题，发布窗口应核对说明。不更改源码版本、已有 ZIP、manifest 或发布指针，不入库本地配置和 artifacts。

2026-12-10，用户要求 NG 导出筛选自动查询，并在查询按钮旁新增重置。已实现日期/机型选择后立即查询、机台/Recipe 文本 500ms 防抖、Enter 立即查询，查询按钮保留刷新；重置恢复昨天、全部机型和空文本，保留导出目录，多个字段只触发一次查询。更新期间保留上次统计并禁用导出，筛选仍可编辑；失败/取消保留统计并标明未更新，旧查询通过取消令牌及版本检查拒绝迟到回填。导出过程仍禁用筛选。详见 [自动查询计划](superpowers/plans/2026-12-10-ng-export-auto-query.md)。

最终 Release 全解决方案构建通过（0 警告/0 错误），新增 `--suite ng-export` 真实窗口专项退出 0，使用本地 TCP 模拟服务验证防抖、日期/机型、Enter、重置、失败保留、迟到结果及取消/关窗连接释放；新专项已纳入完整回归并在 AGENTS.md 登记。日志 `artifacts/ng-export-auto-query-build.log`、`artifacts/ng-export-auto-query-window.log`。未运行完整窗口回归或现场数据库查询。测试客户端已生成：`%LOCALAPPDATA%/RPAFileTransfer-NG-Test-20261210-auto-query/FileTransfer.Client.exe`，publish 退出 0，DLL 哈希及 EXE/DLL 无低完整性标签已核对。未操作用户原有进程、未提交、推送或发布。

2026-12-10，用户反馈固定 330 DIP 的预留区留白不好看，并明确执行“状态与计数合并到目录框、文件名悬停、下方只留细流光”的建议。窗口初始/最小高度收紧至 285 DIP，目录输入框和状态面板在同一个 30 DIP 槽位切换，结果及打开目录入口仍在该槽位；长状态文字省略并可悬停查看全文、当前文件和目标目录，流光条也可悬停查看文件名，移除原来的状态/文件名独立行。重新选择目录恢复显示路径。Release 全解决方案构建通过（0 警告、0 错误，`artifacts/ng-export-inline-progress-build.log`）。隔离源 XAML 布局检查确认打开、查询、导出及结束均保持同一窗高（当前 DPI 下 285.33 DIP）、正常无滚动、路径和状态互斥、文件名提示正确，异常展开内部滚动，预览为 `artifacts/ng-export-inline-progress-preview.png`；未执行现场点击或完整窗口回归。

本轮测试客户端：`%LOCALAPPDATA%/RPAFileTransfer-NG-Test-20261210-inline-progress/FileTransfer.Client.exe`。publish 成功（`artifacts/ng-export-inline-progress-publish.log`），DLL 与本次 Release 构建哈希一致，EXE/DLL 无低完整性标签。未覆盖旧测试目录、未操作 VS、未提交或发布。

2026-12-10，用户实测确认上一版背景同步未解决闪黑，并提供截图：点击导出后窗体底部新增整片区域为黑色。改为手动初始高度/最小高度 330 DIP，统计区及底部进度/文件名使用 Hidden 占位，查询、开始导出、结束不再触发原生窗口自动增高；异常明细通过窗口内滚动查看，仍可手动调整大小，流光模板保留。Release 全解决方案构建通过（0 警告、0 错误，`artifacts/ng-export-stable-layout-build.log`）。源 XAML 的隔离布局检查使用实际只读 ModelSummary 样本（资源合并展开、日期控件以同高度输入框替代），首次打开/查询开始及结束/导出开始及结束均高 330、正常状态滚动高度 0；异常展开仍高 330，内部可滚动。不能等同于现场视觉无闪黑，仍待用户确认。

本轮新测试客户端：`%LOCALAPPDATA%/RPAFileTransfer-NG-Test-20261210-stable-layout/FileTransfer.Client.exe`。本地 publish 退出 0（`artifacts/ng-export-stable-layout-publish.log`），DLL 与当前 Release 哈希一致，EXE/DLL 无低完整性标签。未覆盖已打开的旧测试目录，未操作用户 VS、未运行完整窗口回归、未发布。电脑操作工具此前三次连接均失败（native pipe unavailable），没有成功执行现场点击。

闪黑修复测试客户端已生成：`%LOCALAPPDATA%/RPAFileTransfer-NG-Test-20261210-no-black-flash/FileTransfer.Client.exe`。本地 publish 退出 0（`artifacts/ng-export-no-black-flash-publish.log`），DLL 哈希与本次 Release 构建一致，EXE/DLL ACL 未见低完整性标签。未启动或覆盖此前测试客户端，用户需打开新目录程序验证。

2026-12-10，处理 NG 导出窗口首次打开/显示进度前底部新增区域闪黑。用户确认黑块位于底部/新增进度区域。隔离 WPF 复现显示：`SizeToContent=Height` 增加 42 DIP 内容后窗口从 137.33 增至 179.33 DIP，但底层 `HwndTarget.BackgroundColor` 在白色窗口下仍为黑色。窗口现于 SourceInitialized 及 Background 属性/画刷变化时将底层绘制背景同步为当前主题色，保留自动高度和流光。直接提取本次三个方法的隔离窗口检查确认首次显示、增高、收起、深色背景及画刷色变化均同步正确。Release 全解决方案构建通过，0 警告、0 错误（`artifacts/ng-export-resize-background-build.log`）。实际整窗测试宿主资源上下文无法解析 GhostButton，未作为真实启动证据；现场闪黑消失仍待用户确认。未运行完整窗口回归，未操作用户 VS 或运行中的测试目录，未发布。

2026-12-10，按用户要求生成独立本地测试客户端，目录为 `%LOCALAPPDATA%/RPAFileTransfer-NG-Test-20261210-compact-fixed`，入口 `FileTransfer.Client.exe`。Release publish 退出 0（`artifacts/ng-export-test-client-publish.log`）；程序集 2.2.0.0，与当前 Release 构建 DLL 的 SHA-256 相同，包含四机型紧凑布局及只读绑定修复。核对目录、EXE、DLL 的 ACL 未见低完整性标签，本机用户有完全控制权限；部署副本发布入口关闭。未启动程序、未验证实际导出，未操作 VS 或已有测试目录，未生成更新包或修改线上清单。

2026-12-10，修复四机型统计的运行时 XAML 绑定异常：`ProgressBar.Value` 默认双向绑定，但 `ModelSummary.Share` 是只读计算属性，必须显式 `Mode=OneWay`。已使用实际行模板和只读 CLR 样本复现相同异常，再确认修复后 Value=0.153153153153153、百分比=15.3%。前次隔离验证的数据源是可写 DataTable 列，不能作为只读模型加载成功的证据。Release 全解决方案构建通过，0 警告、0 错误（`artifacts/ng-export-readonly-binding-build.log`）。未运行完整窗口回归，未操作用户 VS 调试进程；已暂停的旧进程需用户重新启动调试才能加载修复。未提交、推送或发布。

2026-12-10，按用户确认的紧凑原型调整 NG 导出统计区：左侧叠层图标加总数，右侧固定 616、9100、AR3000、AR7000 四行（23 DIP），各行显示色点、机型、独立横条、无单位数量及占比；比例以本次查询去重总批次数为分母，零值保留行和空条。移除服务器来源统计及原有分段总条，Recipe 数保留在总数悬停和辅助说明。筛选日期标题缩为“日期”，窗口外边距收紧至 10 DIP，保持原有明暗主题支持。导出进度保留细线流光，与统计比例条分开。Release 全解决方案构建通过，0 警告、0 错误（`artifacts/ng-export-fixed-models-build.log`）；隔离 WPF 检查确认样本 51/236/23/23 对应的显示数值、占比、四色及条长正确，四行总高 92 DIP，零值空条正常。流光位移采样从 -0.252 移至 -0.116，隐藏后动画停止。未运行窗口回归，未进行现场跨服务器导出验证；未提交、推送或发布。

2026-12-10，完成客户端 UI 一致性审查后的两处修复。NG 导出异常明细采用主题色折叠标题和箭头，补齐悬停及键盘焦点边框；连续标注剩余数量、信息卡未标注图标、报表未标注图例和数量统一使用 `AnnotationActionBrush`。导出底栏目录、导出、取消按钮保持 27×26，取消图标统一为 14 DIP，保留已确认的分享图标、统计四色、紧凑布局和流光。两端标注窗口原有颜色断言同步到新资源。Release 全解决方案构建通过，0 警告、0 错误，日志 `artifacts/ui-consistency-build.log`；隔离 WPF 检查确认日间/夜间标题及箭头读取对应主题色，展开/收起双向绑定正常。未运行窗口回归，未核验现场 DPI。未提交、推送或发布。

2026-12-10，修复发布说明缺少 NG 图片导出。根因是自动摘要按路径归类，`NgImageExport*` 先命中报表或图片浏览类别。已在 `LocalReleaseBuilder.SummarizeChanges` 增加 `ngimageexport`/`ng-image-export` 规则，并在 `client-services` 检查中补充断言。2.2.8 的说明已写入 manifest，不能原地替换；已在 `Local/release-notes.txt` 准备 `适用版本: 2.2.9` 的正文，运行中的客户端创建新版本时会直接采用，无需重启。Release 全解决方案构建 0 警告、0 错误，`--suite client-services` 通过。未提交、未推送或修改线上文件。

2026-12-10，修复客户端发布“构建失败”。日志 `artifacts/publish/local-release-2.2.7-*.log` 显示 `RemoteFiles.Client.csproj` 的 `WriteClientPublishingSettings` 目标引用了尚不存在的 `Local/Write-ClientPublishingSettings.ps1`（MSB3073/-196608）。已补齐脚本：读取本机 `publishing.json`，写入发布目录时保留服务器列表、把 `sourceDirectory` 指向仓库根并固定 `enabled=false`；无本机配置时跳过。用 `dotnet publish` 输出到 `artifacts/verification/publish-settings-check` 验证退出码 0、配置字段与程序集版本正确，验证目录已清理。运行中的发布窗口直接“重试”即可，无需重启客户端。细节见[实施记录](superpowers/plans/2026-12-09-bundle-client-publishing-settings.md)。该修复已随上一阶段更改本地提交，未推送或修改线上文件。

2026-12-10，修复 NG 导出细线流光未启动的问题。隔离 WPF 诊断复现原模板高光位移固定为 -1，改用进度条自身属性触发动画后，在 31% 的进度条上实际采样确认亮点从已完成段第 21 像素移至第 57 像素，未完成段亮度不变，控件隐藏后动画停止。关闭系统动画时保留静态高光。客户端 Release 构建通过，0 警告、0 错误，日志为 `artifacts/ng-export-progress-sweep-fix-build.log`。测试客户端位于用户 LocalAppData 下的 `RPAFileTransfer-NG-Test-20261210-sweep-fixed`，未运行回归。

2026-12-10，NG 图片导出进度采用确认的「细线流光」。下载阶段高光扫过 5 DIP 细条的已完成部分，条长仍按实际处理量计算。查找阶段复用原有不确定进度条，已完成段高光仅在进度条可见且系统启用动画时运行。客户端 Release 构建通过，0 警告、0 错误，日志为 `artifacts/ng-export-progress-sweep-build.log`。测试客户端位于用户 LocalAppData 下的 `RPAFileTransfer-NG-Test-20261210-progress-sweep`，未运行回归。

2026-12-10，NG 导出目录为空时提示「请选择导出目录」，导出按钮可悬停查看禁用原因。导出结束后原位显示保存结果，收起进度条和当前文件名，已有文件保存时继续提供「打开目录」。客户端 Release 构建通过，0 警告、0 错误，日志为 `artifacts/ng-export-status-build.log`。测试客户端位于用户 LocalAppData 下的 `RPAFileTransfer-NG-Test-20261210-export-status`，未运行回归。

2026-12-10，NG 导出弹窗机台编号和 RecipeNo 输入框在有内容时显示清除按钮，单击清空对应字段并让焦点回到该输入框，沿用原有筛选变更后的重新查询提示。客户端 Release 构建通过，0 警告、0 错误，日志为 `artifacts/ng-export-clear-filters-build.log`。测试客户端位于用户 LocalAppData 下的 `RPAFileTransfer-NG-Test-20261210-clear-filters`，未运行回归。

2026-12-10，NG 导出兼容旧版查询接口的 RecipeNo 精确匹配。仍由服务端按日期、机型、机台返回 Oracle 结果，客户端在批次去重前做不区分大小写的包含筛选。仅填写 RecipeNo 时显示去重 Recipe 数量，有文件保存时在导出结果旁提供「打开目录」链接，指向该次实际导出目录。客户端 Release 构建通过，0 警告、0 错误，日志为 `artifacts/ng-export-recipe-directory-build.log`。本地测试客户端位于用户 LocalAppData 下的 `RPAFileTransfer-NG-Test-20261210-recipe-directory`。未进行窗口回归或现场查询验证。

2026-12-10，NG 导出分布条和机型图例改用蓝、琥珀、绿、紫分别标识 616、9100、AR3000、AR7000，图例色点由 5 增至 7。客户端 Release 构建通过，0 警告、0 错误，日志为 `artifacts/ng-export-model-colors-build.log`。测试客户端位于用户 LocalAppData 下的 `RPAFileTransfer-NG-Test-20261210-model-colors`，未运行回归。

2026-12-10，按确认的日间原型更新 NG 导出弹窗。统计区上排用叠层图标、总数和按批次数分段的机型分布条，下排合并带色点的机型计数和带服务器图标的来源计数。目录和导出按钮缩至 27×26，导出使用 Font Awesome Regular Share From Square。实际下载进度继续在导出区显示。RemoteFiles.Client Release 构建通过，0 警告、0 错误，日志为 `artifacts/ng-export-distribution-build.log`。独立测试客户端输出至用户 LocalAppData 下的 `RPAFileTransfer-NG-Test-20261210-distribution`，已核对 EXE 无低完整性标签。本轮未跑回归、未部署。

2026-12-10，NG 导出统计按用户要求改成与总览一致的紧凑灰底栏。第一行靠左显示总批次和各机型，第二行显示来源、机台数和 Recipe 数。空闲时隐藏空状态行，取消大数字卡片和等宽列。RemoteFiles.Client Release 构建通过，正常权限测试目录为用户 LocalAppData 下的 `RPAFileTransfer-NG-Test-20261210-stats-compact`。日志为 `artifacts/ng-export-compact-statistics-build.log`，未运行回归。

2026-12-10，NG 图片导出已应用确认的原型。显示去重批次总数、各机型和来源的批次数、机台及 Recipe 数量。查询、目录、导出和取消改为图标，取消用圆形叉号。导出区显示细进度条、已处理张数和百分比。目录默认 `日期_机型/高倍或低倍/图片`，启用 RecipeNo 筛选时增加实际 RecipeNo 层 `日期_机型/RecipeNo/高倍或低倍/图片`。Oracle RecipeNo 改为忽略大小写的包含匹配，同批多条匹配 Recipe 时清单只读一次，图片分别进入相应 Recipe 目录。Release 全解决方案构建通过，正常权限的新本地测试客户端位于用户 LocalAppData 下的 `RPAFileTransfer-NG-Test-20261210-stats`。未运行回归，尚未部署新的服务端模糊查询。

2026-12-10，NG 图片导出弹窗去掉查询结果表，显示按实际导出规则去重后的批次总数，导出异常明细默认折叠。导出前验证能否创建本地子目录，权限不足时在联网查图前提示一次。现场诊断确认 VS 启动的客户端 EXE 从源码目录继承了 Windows 低完整性标签，其进程没有在 D 盘普通目录创建子目录的有效权限。客户端 Release 构建通过，输出到用户本地应用数据目录下的独立测试目录，已核对新 EXE 无低完整性标签。构建日志为 `artifacts/ng-export-compact-client-build.log`。未终止 VS 调试进程，未执行回归测试或发布。

2026-12-10，现场查询显示 ServerName 实际返回 `RCM-AI-01`、`RCM-AI-02`、`RCM-AI-03`，原客户端把名称当成 IP 匹配，导致全部判为未配置。客户端已用预设端点统一名称和 IP，再对批次分组去重。现场只读探测确认 01 的清单接口返回样本 17 张，另外两台仍返回未知命令，需部署之前交付的服务端 1.6.23 才能导出其批次。本轮仅改客户端，Release 全解决方案构建通过，未执行回归或重新制作部署包。

2026-12-10，已为用户现场测试生成服务端手动替换包 `artifacts/packages/FileTransfer.Server-1.6.23-win-x64.zip`。发布参数指定 1.6.23，ZIP 内程序集 1.6.23.0，x64 自包含 .NET 及 WPF 运行时 10.0.16，含 Oracle 驱动和两个 NG 图片导出命令。ZIP 共 404 个文件，SHA-256 为 `CA2C05BB2E07B8A729A6EA239CFD472F16594BEE2F02ECA5085D79E4B4500C82`。服务端 Release 发布、ZIP 完整性及哈希核对通过（`artifacts/server-1.6.23-publish.log`）。保留 1.6.22 回滚包和客户端发布指针，现场配置、updates 和 Logs 排除。暂存目录清理被自动审批策略拦截，`artifacts/server-stage-1.6.23-ngexport` 仍保留。停服备份后覆盖包内文件，用户负责现场替换和测试。

2026-12-10，NG 图片一键导出已实现，见[实施计划](superpowers/plans/2026-12-10-ng-image-export.md)。资源管理器右上角新增图标，独立窗口默认查询昨天。Oracle 只读查询按日期、机型、机台编号及 RecipeNo 筛选，按 ServerName 自动分流，不切换主窗口。文件按日期机型、机台、完整批次、高低倍输出，616 无倍数后缀归高倍。包含进度、取消、分类失败明细和重名保留。Release 全解决方案构建通过（0 警告、0 错误），日志为 `artifacts/ng-image-export-build.log`。未运行回归测试，未提交或部署。实际 Oracle 与三台服务器联调需在更新服务端和客户端后验收。

2026-12-10，NG 总览两个日期控件之间换成短横线。Release 全解决方案构建通过，0 警告、0 错误，未运行回归测试。该调整已随上一阶段更改本地提交。

从列表打开已标注批次时，`RemoteBrowser` 优先选中仍存在的第一张已标注图片，`ImageViewer` 根据首次打开的图片初始化「仅看已标注」。直接打开某张未标注图片仍保留指定图片和全图列表，历史读取失败继续按未知处理。Release 全解决方案构建通过，0 警告、0 错误，未运行回归测试。

NG 总览的日期旁和工具栏连续标注入口共用琥珀色描边播放图标。日期入口仍限定当天，工具栏入口仍覆盖当前页面的待办批次，已完成日期继续显示绿色勾选。

客户端发布配置随包交付见[实施记录](superpowers/plans/2026-12-09-bundle-client-publishing-settings.md)。客户端发布生成部署用配置，自动更新保留已安装的配置。用户接手实际发布验证。现有发布记录及线上文件未修改。

最新 NG 总览和报表复用 `Shared/Theme/ToolbarDatePicker.xaml`。总览支持弹出日历、键入日期和按 Enter 查询，保留昨天截止的默认近七天。工具栏采用「保留状态文字」方案，未标注仍是琥珀时钟。上方标题改为「NG统计」，悬停说明统计包含没有截图文件夹的记录，下方为当前机台可匹配截图目录的批次。SQL、统计接口和连续标注队列沿用原逻辑。回归测试仅在用户明确要求时执行。

已用现场服务只读接口复现：2026-12-01 至 12-08 的 616 统计为 336 已标注、58 未标注，616 下 15 台机台的总览共返回 249 批且全部已标注。按日查询确认 58 批全部来自 12-01，当日 616 统计为 63 已标注、58 未标注。逐一核对 15 台机台目录和已有 SaveImages，均无 `20261201`，当日总览全为零，616 根下也无这一天的目录。全局统计按 Oracle 对线和标注表统计，总览只显示匹配到当前共享截图目录的批次。尚未查到截图目录为何缺失。Release 全解决方案构建与单次 `ng-overview` 窗口专项通过，日志为 `artifacts/ng-calendar-build.log` 和 `artifacts/ng-calendar-overview.log`。

此前工具栏曾采用第二套「日历快捷标记」，经一次 Release 构建通过。用户随后选择「保留状态文字」及第二套的未标注时钟图标，以上方最新记录为准。

2026-12-09 总览连续标注与绿勾查看已标注图片已实施，见[实施计划](superpowers/plans/2026-12-09-ng-page-annotation.md)。标注窗绿勾通过 `ImageViewer.ApplyAnnotationFilterAsync` 勾选「仅看已标注」，保留已有记录的当前图，或切至第一张有记录的图片，再展开所选图片自己的历史。切图仍经过草稿确认。

工具栏琥珀色播放图标从 `NgOverviewView` 提交当前查询、当前筛选下的待办批次快照，按页面日期、批次顺序处理，包含折叠日期组。仅显示已标注、尚未查询或待办为零时禁用。日期行继续使用单日队列。两种入口复用 `DayAnnotationSession`、`RemoteBrowser` 和同一标注窗口，保留完整路径及会话隔离。用户已授权本地提交，未推送或发布。

本轮 Release 构建（0 警告、0 错误）、完整冒烟 225 项、图片专项和完整 WPF 回归均通过。最终 WPF 日志为 `artifacts/ng-page-annotation-windows-complete.log`。同步了旧的状态及工具栏图标断言。用户要求回归测试不要一直跑，最后一轮已退出，未新开测试。

目标为稳定性、减少缺陷、性能、可读性及适度扩展，按阶段执行并汇报。用户将重点明确为“大类职责拆分”，第九阶段 RemoteBrowser 的 NG 组件拆分已完成。此前重构提交和推送已完成；最新授权为本节下方的连续标注功能及验证，不含提交、推送或发版。

最新局部请求为修复 1920×1080 下标签区挤出备注文本框的问题。Shared/Annotations/AnnotationPanel.cs 不再固定占用九行：以表单滚动区实际 ViewportHeight 扣除其他字段的 DesiredSize，按整行缩放标签区，最多 288 DIP/九行、最少一行；窗口尺寸、字段高度、底部操作区和标签可见性变化均会重新计算。优先为备注及操作人留空间，极小窗口仍可整表滚动。不按物理分辨率硬编码，兼容系统缩放。此前固定九行规则已更新。

## 最新局部优化与发布前审查（2026-12-09，已完成）

- 手册最新排版以用户当前保存的文档为准（封面已被用户改为“操作手册”，必须保留）：章节调整为1资源管理器功能、2标注（只看NG及完整标注窗口）、3报表、4更新。分别替换为用户新给的 d6c10bb6、5413308e、04c57c24、7f740d86 四图；报表仍为 ac080732。五图统一7.2英寸宽，保持原比例、完整显示、取消旧标注图裁切。现有正文和表格单元格原文逐项核对保留，只移动位置、拆分原功能表和调整标题/图注。7页，1500字符以内；原生Word刷新目录与页码并逐页检查。改前快照及保护清单在 artifacts/manual-20261209/before-order-and-new-screenshots-* 和 order-preservation-manifest.json，最终渲染 reordered-render。禁止用旧生成器重建覆盖用户更改，未提交/推送。

- 手册最新局部补图：按用户新提供的 ac080732 标注报表截图，在文件/报表章节后新增独立报表展示页（第6页），发布章顺延第7页。共7页、1387非空字符、5张图；全部已有段落、用户补充以及两处现场目录均保留，仅调整后续图号与目录页码。第2/6/7页已复核，其余正文页渲染像素与此前一致。仅修改现有DOCX，未重跑旧全文生成器，未提交/推送。

- 最新手册已按用户反馈补充整体界面：第3页用完整客户端/NG主窗图替代裁切总览；第5页新增资源管理器完整窗口（服务端栏、目录树、文件列表及状态栏）；保留标注和发布图，总计4张。现为6页、1363非空字符。用户已直接修改该Word，已识别并保留新增“勾选只看NG复选框”以及全部现有段落、两处路径说明。后续必须直接在现有DOCX局部修改，不可重跑旧构建器覆盖用户文字。修改前备份在 artifacts/manual-20261209/user-edited-before-overall.docx，最新渲染 complete-ui-render。除必要图注调整，已逐段核对用户文字无丢失；检查新图所在页及与上一轮渲染相同的其余页。未提交或推送。

- 手册最新要求为“1500字以内、配少量截图”，并补充现场部署与更新目录。已覆盖同名 Word 为 6 页图文版，含封面、修订表、目录及图注共 1326 个非空字符，正文嵌入 3 张实际界面参考截图（总览、标注表单、发布窗口）。第6页明确部署根目录 `D:\RPASoftwares\FileTransfer`、服务端子目录 `FileTransfer.Server`、客户端更新包目录 `D:\RPASoftwares\FileTransfer\FileTransfer.Server\updates`（ZIP与manifest.json）。窗口截图工具重试及内核重置后仍报 native pipe unavailable，已告知用户，本次使用其此前提供的实际截图，不声称新截或最新版本；标注图采用 Word 原生裁切。原生 Word 更新目录及页码后逐页检查通过；最新新增目录不改变前5页。未再次提交或推送。

- 本轮代码已本地提交为 `70ba04e`（完善连续标注与NG总览，统一发布说明并修复打包缓存），未推送。提交前 Release 全解决方案构建 0 警告/0 错误，独立审查未发现阻止提交的问题，未运行新一轮窗口测试。
- 用户随后要求按其 Word 模板生成手册，并明确“简单介绍、10 页内”。已交付 `docs/manuals/文件互传与远程文件管理操作及点检手册_V1.0.docx`，最终 7 页；沿用模板标志页眉、页码、封面、修订表及字体，合并修订页与目录，内容仅含连接、NG 标注、文件／报表、更新发布、点检问题。通过隐藏 Word 实例刷新目录并导出，7 页逐页检查，页码对应、无表格截断；模板原文件哈希未变。该手册及本条交接为提交后的新增文档工作，未自动再次提交或推送。渲染等中间产物位于 `artifacts/manual-20261209`，非交付文件。

- 本轮收尾：用户授权把当前功能改动提交为本地 Git 版本，然后按提供的 Word 模板编制操作/点检手册，未要求推送。提交前再次执行 Release 全解决方案构建，0 警告/0 错误；独立只读审查未发现阻止提交的实质问题。仍遵从此前不运行窗口测试的要求。实际提交哈希以 Git 最新记录为准；手册是提交后的单独交付，不自动再次提交。

- 最新问题：客户端准备 2.2.5 的日志 `artifacts/publish/local-release-2.2.5-433ad3953c754a90a7732429df9253af.log` 显示 Release 编译及 225 项冒烟通过，失败在 self-contained publish 下载 10.0.16 运行时包，用户级 NuGet 包目录和 HTTP 缓存拒绝写入。`Local/publish-update.ps1` 已改用 `artifacts/nuget/packages` 与 `artifacts/nuget/http-cache` 持久缓存，仅进程内覆盖环境变量并 finally 恢复；无需运行中客户端先升级，重试会重新读取外部脚本。未修改全局权限或服务器。
- 此次采用同版本参数 `2.2.5` 在 `artifacts/verification/nuget-publish-fix-20261209/client` 完成 self-contained publish，退出码 0，程序集确认为 2.2.5，包含 coreclr.dll 和 PresentationFramework.dll。发布脚本语法检查通过；首次运行时还原耗时 4.65 分钟，缓存供下次复用。日志 `artifacts/verification-nuget-publish-fix.log`；未创建正式 `artifacts/updates/2.2.5`，current-release 仍引用 2.2.4，未上传或修改线上。用户当前发布弹窗可直接重试，不必重启客户端。清理本次独立验证目录被自动审批策略拦截，已保留，不再尝试绕过删除；不影响发版重试。

- 用户最新确认的日期逻辑：NG 总览默认截至昨天的近七天；快捷按钮保留“今天”（开始/结束均为当天，单独查询当天）和“近 7 天”（截至昨天），不提供“昨天”。两个快捷高亮按各自范围判断，手动日期仍保留，没有改变报表 SQL 或统计口径。同步已有窗口/状态检查的预期值，但按当前用户要求未执行测试或构建，未提交或发布。

- 最新局部布局对齐：统计行、筛选工具栏、日期分组统一 12 DIP 左右外边距，统计/工具栏内边距统一 8 DIP，去掉日期 Expander 多余的 4 DIP 包装缩进；日期展开箭头及批次卡片起点与上方内容采用同一内边线。统计行新增 HeaderBrush 灰底与 4 DIP 圆角，保持无外框、紧凑靠左及统计在上。遵从用户观察效果阶段要求，本次未测试、未构建、未提交或发布。

- 用户要求先上下对调观察效果：当前机型统计栏在上，日期/筛选工具栏在下，仅移动 NG 总览 DockPanel 中两个现有区块，不改颜色、查询或统计逻辑。本次按要求未执行测试或构建，未提交、未发布，等待用户观察反馈。

- 用户已选择统计原型“紧凑靠左 · 推荐”并授权实施：总览统计去掉可见日期、外框与强制铺满，四个机型使用横向内容自适应布局靠左排列，仅保留机型间细分隔线；移除 650 DIP 最小宽度，窄窗口仍可横向滚动。实际查询日期移入整行 ToolTip，统计故障提示保留。日期查询及统计口径未修改。
- 当前统一操作琥珀色为明暗主题共同的 `AnnotationActionBrush=#C18B2D`，与所选原型一致；总览统计未标注数、工具栏未标注数、批次圆点及连续标注提示共用此资源，普通警告 `WarningBrush` 不改。下方旧记录中的 #E2B45E 是此前历史状态。
- 本次局部修改完成后 Release 全解决方案构建通过（0 警告/0 错误），未运行窗口测试、未提交或发布；此前 225 项冒烟结果不代表此次视觉验证。

- 最新统计栏精简：移除“NG 统计”标题及右侧“已标注／未标注”图例，仅保留已查询日期和各机型彩色数字；行最小高度改为 30 DIP。机型块悬停显示机型及两类数量，整行提示区分全机台统计与工具栏当前机台计数。工具栏仍保留筛选文字及交互。此次仅 Release 构建通过（0 警告/0 错误），未运行窗口测试，未提交或发布；下方 225 项冒烟是此前逻辑改动验证。

- 最新授权是 NG 总览优化建议 1–5 加两项：完成日期首次默认折叠、组间距收紧、焦点与悬停区分、半粗体文字层级、主窗右上图标统一；总览增加日期范围全机型 NG 统计；发布/升级说明重点加粗。实施计划见 [总览统计与说明优化](superpowers/plans/2026-12-09-ng-overview-statistics-polish.md)。不含提交、推送或发版。
- `NgProgressViewModel` 新增统计快照、日期和状态，宿主传入已有 `GetAnnotationStatisticsAsync`；与批次请求并行并共用取消/身份检查，统计故障单独提示，不阻断机台批次列表。条带跟随已查询日期，不随批次状态筛选改变；明确统计是当前服务器全机台，下方是当前机台。复用现有接口，不需要新增服务端部署。窄窗口统计行可横向滚动。
- 完成日期首次折叠，只展开第一个未完成日期；刷新与筛选保留用户选择。批次卡片仍是内容自适应紧凑宽度、12 DIP/SemiBold；组间空白缩小，辅助控件文字用次级色，状态琥珀/绿色保留。主窗右上命令统一尺寸与图标大小，升级入口仍仅在有新版时显示蓝色圆形按钮。
- 发布与升级弹窗共用 `RemoteFiles.Client/Controls/ReleaseNotesView.cs`，`ReleaseNotesFormatting` 只处理有限的粗体标记和历史纯文本标题/首要点。使用 InkBrush 加粗呈现重点，深色主题仍可读，说明可选择复制且内部滚动，升级确认窗固定尺寸和底部按钮结构保留。清单仍为纯文本，未动当前版本、发布记录、线上文件或本地配置。
- 新增 `Transfer.SmokeTests/NgOverviewStateChecks.cs` 直接链接不依赖 WPF 的总览状态和说明解析器，验证日期口径、展开保留、独立计数、统计故障、取消与过期响应、粗体文本兼容。独立审查发现连续标注写回未校准全机型统计，已在连续 UpdateBatch 末尾补充受日期/会话保护的 QueueReconcile，并新增队列校准同时更新统计的检查；原审查智能体复核确认闭合，无其他实质发现。
- 最新最终 Release 构建 0 警告/0 错误；完整冒烟 225 项通过，日志 `artifacts/ng-overview-polish-smoke.log`。按用户要求未运行窗口测试；窗口回归中的说明控件断言已同步为 RichTextBox，不能宣称真实窗口视觉验证已通过。未提交、推送或发布。

- 用户选择批次卡片原型 A 后反馈等宽块太宽，现已恢复按内容自适应的紧凑宽度：最小宽 50 DIP、左右内边距 6 DIP、文字/状态间距 4 DIP、横向卡片间距 6 DIP。保留浅底细边框、32 DIP 高度、淡蓝悬停/选中、统一状态色及完整批次号，不恢复省略号。
- 用户最新要求试用总览整页半粗体：NgOverviewView 根节点、局部按钮/筛选/进度样式和日期输入框统一 SemiBold，保留原字号与颜色，不影响其他页面。Release 构建通过（0 警告/0 错误）；沿用不运行窗口测试要求，未提交或发布。
- 批次号字体按用户要求恢复原 12 DIP / SemiBold 半粗体，普通和焦点状态字重一致，避免切换时宽度跳动。最新仅 Release 构建通过（0 警告/0 错误），沿用用户要求不运行窗口测试，未提交或发布。
- 最新宽度调整仅执行 Release 构建，通过（0 警告/0 错误）。用户明确要求不运行窗口测试，本次未运行；先前窗口证据为宽度调整前的结果。未提交、推送或发布。
- 此前用户要求暂停时，“播放箭头改白”和“日期/批次/筛选未标注圆点同色”的改动已在暂停消息前写入；本次没有回退这些已授权调整。当前 AnnotationActionInkBrush 为 #FFFFFF，NG 未标注圆点共用 AnnotationActionBrush，与绿色完成状态区分。暂停期间仅生成了原型素材，没有继续改产品代码。


- 最新状态口径修复：信息卡图标由整批历史决定，只要本批有任一图片已标注，即使当前图片未标注也显示绿色勾选；悬停说明“本批已标注，当前图片未标注”。当前图片的 IsEditing、提交/修改按钮、撤销及历史点击仍按本图，不误用其他图片记录。Context.HasAnnotations/Model.BatchHasAnnotations 无额外网络调用，历史读取失败仍为红色未知。
- 此修复先用“已标一张后切到另一张仍为绿”窗口检查复现红灯（artifacts/batch-status-red.log），修复后 Release 构建 0 警告/0 错误，annotation 专项通过（artifacts/batch-status-green.log，含删除最后一条再打开恢复琥珀色），continuous-annotation 专项通过（artifacts/continuous-batch-status.log）。没有提交或发布。
- 日期连续入口为无外框“琥珀圆形播放＋完成数/总数”，位于日期右侧，保留悬停底色、手形指针、ToolTip 和键盘入口；进度数字恢复中性文字色，全部完成为绿色对勾只读。标注窗口顶部操作组仍保留原共用细框，未移除。
- 用户反馈两处琥珀色不一致，确认原因为浅/深主题 WarningBrush 不同。增加两主题同值 AnnotationActionBrush=#E2B45E、AnnotationActionInkBrush=#FFFFFF，日期入口和深色标注窗口批次/操作使用统一动作强调色；不修改通用 WarningBrush，避免影响其他状态提示。最新 Release 构建 0 警告/0 错误，ng-overview、continuous-annotation 专项通过（artifacts/ng-unified-amber.log、continuous-unified-amber.log），未提交或发布。


- 普通/连续始终共用 ImageViewer：36 DIP 标题栏、40 DIP 状态栏、同一右侧信息卡，卡片文件名固定两行，备注九行自适应保留。最新 UI 精简已经实现：顶部批次只保留完整号码，与跳过/重试/结束共用琥珀色细框；操作按钮 24 DIP、图标 12 DIP，共用框 26 DIP，上边距 2 DIP 做轻微视觉下移。保留悬停语义、标题栏命中和窄窗口防重叠。
- 底部不再显示“已标注”“剩余”文字：绿色圆圈勾选图标＋完成数/总数，琥珀色待办时钟图标＋剩余数。说明放 ToolTip 和 Automation HelpText，保留上一批保存提示，不重复顶部批次。
- 换批时隐藏批次号并保留占位，居中显示细小不定进度条，无“正在换批/加载标注”文案；读图/历史失败仍显示真实错误及重试，断线/结束状态保留。信息卡去掉“异常标注”标题，保留右侧图片位置、批次/文件名、时间和状态，不改变标注业务。
- 最新信息卡布局：第一行左侧为机台、日期、完整批次号（仅显示层去掉“批次”装饰词，不修改 Context/数据库身份），右侧为状态图标及历史入口；中间文件名固定两行；底行时间在左，图片位置只显示 X / Y、靠最右，悬停保留完整“第 X / Y 张”说明。状态使用绿色勾选/琥珀待办/蓝色写入中/红色未知图标，禁用时仍能悬停查看状态，已标注图标可展开历史。
- 最新信息卡验证：Release 构建 0 警告/0 错误；continuous-annotation 专项退出 0（artifacts/continuous-status-icons.log）；annotation 专项在更新预期文本/图标断言后，一次“仅看已标注保留图片和预览”检查失败（artifacts/annotation-status-icons.log），未改该筛选逻辑/断言，串行复跑退出 0（artifacts/annotation-status-icons-retry.log）。这次时序波动未确认根因，不宣称修复。ServerAnnotationWindowChecks 同步检查图标 Stroke 与状态辅助名称。
- 日期入口现集成在圆点/进度提示中，结束自动关窗、跳过不计完成均保留。 最新局部调整：日期进度在全部完成时保留绿色只读提示；未完成时可点击继续标注，撤销导致未完成时绑定自动恢复。此显示调整仅执行 Release 构建，通过（0 警告/0 错误），未重跑窗口专项。
- 最新 UI 验证：Release 构建 0 警告/0 错误；continuous-annotation 专项退出 0（artifacts/continuous-icon-group.log），annotation 专项退出 0（artifacts/annotation-icon-group.log）。覆盖共用琥珀框、图标颜色/实际尺寸、底部图标和语义、去标题、窄窗口及换批/失败/断线/自动关闭。
- 发布前独立只读审查已相对 HEAD 8a708750 覆盖全部 Git 改动（12 tracked＋5 untracked，当时索引无 staged），未发现明确本轮引入的可操作问题。审查快照在最新“简化文字/底部图标/共用框”这些局部 UI 调整之前；上述最新专项覆盖了后续 UI 变化。
- 审查验证：Release 构建退出 0（artifacts/prepublish-build.log），完整冒烟 212 项退出 0（artifacts/prepublish-smoke.log）。完整窗口首跑在未修改的 ViewerStateChecks.cs:122 缩略图关闭排队检查失败（artifacts/prepublish-windows.log），串行复跑退出 0（artifacts/prepublish-windows-retry.log）。这是未确认根因的既有时序波动，不能说已修复；本轮没有修改该测试或缩略图实现。
- 未验证生产 Oracle/实际服务器部署及现场所有 DPI。没有提交、推送、发版、版本或服务端接口变化。后续用户可自行走现有发布流程，不自动操作。

## 当前功能：按日期连续标注

- NG 日期行的“圆点＋进度”可点击继续标注，取当前机台该日期完整队列，已有标注批次跳过；每批提交一张导致 NG 的关键图即可进入下一批，不要求整批图片全部标注，不跨日期。
- `Shared/Annotations/DayAnnotationSession.cs` 管理纯状态队列、完成/跳过计数、重试和取消；`ContinuousAnnotationBar` 使用现有主题色显示完整批次、机台、日期和进度，支持跳过/重试/结束。
- `ImageViewer` 复用同一个窗口，切批时取消旧主图、释放旧缩略图服务和表单，清空归类/方案/备注并保留操作人。新批次内容未准备好、主图损坏、下一批加载失败、结束或断线时隐藏并禁用表单；失败不把旧图/旧表单当成下一批。
- `RemoteBrowser` 负责日期事件、连接身份检查和成功即时回写；`BrowserAnnotationWorkflow` 连续模式重新读取目录/历史，避免重试命中短期空目录缓存。普通单批提交、修改、撤销关闭窗口及原焦点行为保留。复用现有接口，不需要部署服务端接口更新；共享 UI 代码仍同时编译两端。
- 下一批失败明确保留上一批已保存提示，重试只加载内容、不重复提交；跳过保持未标注，结束后再次开始仍能处理。连续模式修改/撤销分支停留当前批次并重读历史。
- 审查修复了 action 完成后清掉图片加载错误、构造函数复制闭包捕获首批 images，以及关闭后迟到刷新三处边界；新增真实窗口检查覆盖损坏首图、恢复重试、切批复制双格式及跳过操作人保留。
- 新增专项 `dotnet run --project .\Transfer.WindowTests -c Release --no-build -- --suite continuous-annotation`，包含无窗口队列检查和真实窗口闭环；完整窗口回归也执行该功能。最终验证结果见下方，不以旧结果替代。

## 本轮验证（2026-12-09）

- 最终 Release 构建：退出 0，0 警告、0 错误，两端共享 UI 均编译；证据 `artifacts/day-annotation-build.log`。
- 最终完整冒烟：退出 0，212 项通过；证据 `artifacts/day-annotation-smoke.log`。
- 最终完整 WPF 窗口回归：退出 0，包含普通标注、原单批下一批定位、连续标注、报表及两端窗口；证据 `artifacts/day-annotation-windows.log`。新增专项单独运行也通过，证据 `artifacts/day-annotation-ui.log`。
- 独立只读审查的确定问题已修复并覆盖回归，关闭后晚到刷新通过统一 lifetime 入口阻止。`git diff --check` 无空白错误。
- 补充窗口检查过程中有一次因测试未自动确认“跳过未提交草稿”而阻塞，已补上确认框处理后重跑通过；仅结束了本轮测试进程，没有停止用户调试进程。
- 没有提交/推送、没有修改版本或发布记录、没有生成更新包或修改线上；服务端无需为该功能升级接口。后续由用户决定本地体验或发布。

## Git 与工作区

- 前四阶段及更新确认窗修复已在 `94f3db2bac6bf6caaa4871dcc38dafeac4691d9a` 提交并推送 main。
- 第五、八阶段、收尾、第九阶段及固定九行标签调整已统一提交并推送为 `8a70875`。当前自适应高度修复在此基线上，尚未提交；不要恢复旧代码覆盖重构。
- 已执行 `git rm --cached -- RemoteFiles.Client/publishing.json`，所以索引中显示删除；本机文件仍在，项目可见，.gitignore 已忽略，配置及示例均不分发。不要重新将本地配置加入提交，不输出其内容。
- 当前授权仅为连续标注功能实施与验证；未授权本轮提交、推送或发版。旧的提交授权已完成，不延续到新功能。禁止 git add .，不将现场配置、产物和临时文件加入提交。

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

最新自适应高度修复：Release 全解决方案构建通过，0 警告、0 错误。用户随后明确要求运行窗口测试，实际执行 `dotnet run --project .\Transfer.WindowTests -c Release --no-build -- --suite annotation`，退出码 0；自适应范围、备注及操作人处于表单可见区域的断言通过，包含客户端及服务端共用标注表单、提交/撤销及筛选交互。日志 `artifacts/remark-adaptive-window.log`。没有切换现场物理分辨率或系统 DPI，也未重跑完整窗口回归；未提交、推送或发版。

固定九行版本按用户要求未运行构建或测试。此前八行版本的 Release 构建和 annotation 专项曾通过，日志 `artifacts/remark-tags-height-annotation.log`；下面为此前第九阶段的验证记录，均不能替代当前自适应修复的窗口验证。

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
