# 当前交接

更新于 2026-12-24。先读 [协作约定](../AGENTS.md) 和 [路线图](REFACTORING_ROADMAP.md)，再核对 Git 状态。长期规则、阶段进度和测量数据分别维护，后续直接更新这几份记录。

## 当前工作 · 客户端 2.4.0 与经典版 2.3.0 回退

[复核清单与测试证据](superpowers/plans/2026-12-16-files-ui.md#f4-review) · [视觉规范](manuals/files-ui/README.md)

「开始标注」首次查询为全部机台着色，有待办显示橙点，零待办含零批次显示绿点。NgProgressViewModel 优先使用统计响应的 Machines。旧服务端只有机型汇总且存在待办时，RemoteFileClient.GetPendingMachinesAsync 使用 NG 导出查询和标注报表按机台、日期、完整批次关联。两次范围请求，无需点击其他机台，不下载图片。查询失败不误标绿色。Release 零警告零错误，237 项冒烟、完整 WPF 和 ng-preview 专项通过。实图见 artifacts/machine-dots-9fe404c0/ng-matrix.png。未部署或实测现场 Oracle，需核对旧版大范围查询耗时。

快速访问已支持折叠。共享目录标题固定，子目录独立滚动。发布更新与版本下载移入设置，仍按发布配置和新版本可用性分别显示。服务器标签保留 Files 反向圆角，补齐焦点、关闭热区和地址勾选同步。连接结果回到所属标签，侧栏集中业务入口，标签显示 IPv4 尾号，地址栏从共享根目录开始。缩略图排队取得槽位后再次检查取消。F5 已实现，F6 已完成本机检查。

项目版采用冷灰白配色，正文 12 DIP，侧栏、文件和日期行分别高 28、30、32 DIP。新版客户端将 NG 总览改为「开始标注」，移除「只看 NG」复选框，默认显示紧凑矩阵。顶部单行展示，移除状态筛选，日期和统计浮层限制在总览内部。Release 与 ng-overview、ng-preview、annotation 专项通过，实测图见 `artifacts/ng-stats-design/`。批次行高 26 DIP，最小列宽 104 DIP，列间隔 4 DIP，状态图标与批次号间隔 3 DIP。单击选中，双击或 Enter 打开。列表播放覆盖所选时段，日历播放仅限当天。明细仅为已标注批次显示大图和底部标注信息。

[F6 数据和现场清单](superpowers/plans/2026-12-16-files-ui.md#f6-local)保留在本机。去阴影 A 款已嵌入 WPF 和 EXE。客户端 2.4.0 起为新版，经典版固定使用原始 2.3.0 包。发布前先部署服务端 1.6.24 并核对每台服务器的经典包，见[切换与验证](REFACTORING_ROADMAP.md#classic-client)。仅生成本地服务端包 `artifacts/packages/FileTransfer.Server-1.6.24-win-x64.zip`，404 个文件逐一比对通过，SHA-256 见同名 .sha256。旧包 1.6.23 不支持经典版回退。用户自行部署，未操作现场。当前 2.3.0 发布指针未改。2.4.0 发布说明已准备，客户端由用户通过自动发布功能打包上线。

本机证据在 `artifacts/classic-check/`。Release 零警告零错误、228 项冒烟和最终完整 WPF 通过。首轮服务器选择弹层断言失败，后续通过。第二轮最近连接恢复测试早于配置写入，已改为等待连接保存结束。通过 FILETRANSFER_CLASSIC_ZIP 指向原始 ZIP 复测真实回环，覆盖缓存、离线解压、同长度篡改和新版清单隔离。隔离目录演练替换程序和保留配置，重启调用以模拟代替。未验证生产服务器或现场跨版本启动。

本地独立版 `2.3.0.1-local` 位于 `%LOCALAPPDATA%\Programs\RPA-FileTransfer\2.3.0.1-local`，已验证启动，未包含后续 NG 图标、间距调整和 F5。按用户要求仅本地试用，未推送服务器。本地发布清单仍指向 2.3.0。

## 第十二阶段 · 原型已移除

- 客户端和服务端保留 C#。Rust 原型及测试入口已移除，整体重构时再重新设计。保留[历史测量结果](superpowers/plans/2026-12-16-lightweight-baseline.md)和原始数据。
- 后续按用户指令推进。第六、七阶段仍待现场数据验证。

## 第十一阶段 · 客户端图片轻量化

- 同一批次的大图、预取和缩略图共享 ImageReadCache。解码大图、原始字节、缩略图分别有界。换批和关窗时取消读取并清理引用。主要位置为 Shared/ImageViewer.cs 和 Shared/Viewers。
- Release 构建零警告、零错误，viewer-state、完整冒烟 225 项及完整 WPF 回归通过。日志为 `artifacts/stage11-smoke.log` 和 `artifacts/stage11-wpf.log`。
- [性能实测与复现方法](superpowers/plans/2026-12-16-lightweight-baseline.md)采用回环服务、合成图片、JSON 报表和屏幕外窗口。三轮顺序浏览 500 张均只读取 500 次，私有内存中位 798.4 → 371.0 MiB，仍高于讨论目标 350 MiB。后续优先拆分测量切批耗时和 WPF 原生内存波动。测试代码在 Transfer.WindowTests/Performance，换版本注意校验采样插入点。

## 保留事项

- 已有 NG 日期改动仍在工作区。总览默认近七天截至昨天，点击日期文字区域打开日历，选定日期合并自动查询。已移除文本编辑和 Enter 回调。旧日期计划的完整记录合入下方。
- 现场曾报告 2.2.11 在 1920×1080 初次打开标注时大片白底，未复现。需核实实际程序集、缩放比例、触发条件、调整窗口后是否恢复。暂不能认定显卡、DPI 或远程桌面是原因。历史图片悬停曾超时，后续回归通过，根因未确认。
- 客户端源码基线 2.4.0，发布构建可覆盖版本。历史服务端手动交付 1.6.22，线上实际运行版本未核实。发布前重新核对本地指针、清单和哈希，不复用历史授权。
- 本机配置保持未跟踪，不清理现场配置。此前自动审批曾拦截删除部分测试副本，清理前需核对绝对路径与发布引用。

<details>
<summary>2026-12-11 NG 日期调整与专项验证原记录</summary>

# NG 总览日期自动刷新与样式对齐

用户要求总览日期筛选与 NG 导出弹窗一致：日期改变自动查询，控件样式对齐。用户后续明确整框点击直接打开日历，取消上一轮保留文本编辑的实现。保留查询按钮、今天与截至昨天近七天，不变更默认日期或统计口径。

实施：NgOverviewView 用短 DispatcherTimer 合并同一回合的日期变更，快捷范围/默认初始化抑制逐字段查询，查询按钮立即刷新并停止待执行任务。日期变更继续使旧结果和请求失效，不开放旧批次操作。定时回调检查加载、可见、启用、会话及机台路径身份，卸载/隐藏取消排队查询；网络仍由宿主和原 ViewModel 负责。共享 ToolbarDatePicker 明确常规字重，总览采用与导出相同的不可编辑模式；整框按钮负责打开日历，不选中文字。

- [x] 补充 ng-overview 专项：日期自动触发、双日期合并、快捷/Enter 无重复、卸载取消排队请求；先观察失败。
- [x] 实现局部调度及共享日期编辑模板。
- [x] Release 全解决方案构建（两端共享编译），串行 ng-overview、ng-export 专项。
- [x] 更新验证证据及交接。不提交、推送、发布或操作用户运行中程序。

实际验证：首先观察日期选择后未发出查询事件的失败（`artifacts/ng-date-auto-red.log`）。最终 Release 全解决方案构建通过，0 警告/0 错误（`artifacts/ng-date-auto-build.log`）；ng-overview（`artifacts/ng-date-auto-overview.log`）与 ng-export（`artifacts/ng-date-auto-export.log`）专项串行运行，均退出 0。首次修复后专项仍在首次事件处失败，原因为测试在 Loaded 前操作控件，已先等待宿主加载以模拟真实用户交互；初始化日期仍验证不会产生额外排队查询。

独立只读审查未发现本轮引入的确定性回归。未提交、推送或发布。

后续点击行为修正：先观察“不进入文字编辑”检查失败（`artifacts/ng-date-calendar-red.log`），移除两个日期控件的 IsTextEditable=True 及文本 Enter 回调。最终 Release 构建 0 警告/0 错误（`artifacts/ng-date-calendar-build.log`），ng-overview 专项退出 0（`artifacts/ng-date-calendar-overview.log`）；命中测试确认日期文字位置由日历按钮接收点击，实际 Calendar 选择同步日期并自动查询一次。未执行新一轮完整回归或发布。

</details>
