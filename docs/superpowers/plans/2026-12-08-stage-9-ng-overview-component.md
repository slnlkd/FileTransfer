# 第九阶段：NG 进度组件职责拆分 Implementation Plan

> **For agentic workers:** Use superpowers:executing-plans 在当前工作区逐项执行，保留已有重构；用户已授权实施本阶段，不提交、推送或发版。

**Goal:** 将 RemoteBrowser 内的 NG 进度面板拆为独立视图组件，减少主类同时承担面板细节和浏览器编排的职责。

**Architecture:** NgOverviewView 自有 XAML、局部样式和交互，复用 NgProgressViewModel，负责日期、筛选、计数、批次菜单和卡片定位。RemoteBrowser 负责连接身份、网络查询调用、文件/标注窗口操作，事件载荷仅含批次与会话版本，不向状态对象传控件。

**Tech Stack:** 现有 .NET 10/WPF、共享源码链接、现有主题和测试程序。

**Spec:** 用户认可的上一轮 NG 面板拆分方案及本轮“执行下一阶段重构”；AGENTS.md。

## Global Constraints

- 当前工作区已有第五、八阶段及收尾未提交改动，全部保留；publishing.json 的索引删除保持，禁止读取或打印现场配置。
- 不修改服务端协议、SQL、项目版本或当前发布包；不实施第六、七阶段，不拆目录树或图片窗口。
- 保持布局、样式键、快捷日期、计数、筛选、展开/滚动、菜单复制、批次身份与标注后定位行为。
- 新 XAML 通过 Page 链接同时编译到远程客户端/服务端；不能依赖宿主私有 NG 资源，也不能用根 NameScope 别名掩盖组件边界。

## 接口与文件

- 新增 `Shared/Browser/NgOverviewView.xaml` 与 `.xaml.cs`：Model、StartText/EndText、SessionVersion、CanCopyBatch；QueryRequested/ReturnRequested、BatchOpenRequested/BatchCopyRequested；EnsureDefaultDates、ResetResult、Render、FocusBatchAsync。
- `NgBatchRequestEventArgs` 同组件源码，携带 RemoteNgBatch 与菜单创建时的 SessionVersion，宿主拒绝旧连接请求。
- `Shared/Browser/NgProgressViewModel.cs`：仅补充保留结果的 CancelPendingQuery，供卸载取消并拒绝迟到查询，不重复实现状态。
- `Shared/RemoteBrowser.xaml/.cs`：替换内嵌面板，移除面板私有样式/事件，改用组件接口与现有 Model，保留网络请求身份与标注编排。
- 远程两端 `.csproj`：Page 链接新组件，兼容当前通配 Compile 链接，防止重复代码项。
- `Transfer.WindowTests/NgOverviewViewChecks.cs`：独立组件行为；既有标注/交互测试按子 NameScope 查控件。

## Review Focus

1. 独立组件缺少宿主资源时仍能加载；两端主题与事件绑定正确。
2. 日期修改、无效查询、快速日期和筛选后，旧结果/错误提示与计数一致。
3. 面板卸载、断连、日期变化、重连后拒绝迟到结果和菜单请求。
4. 标注成功后复用列表容器、跨日展开和键盘定位，普通关闭不自动跳批次。
5. 右键复制和卡片点击使用完整批次路径，多个浏览器实例互不影响。

## Task 1：组件行为检查

- [x] 加独立组件测试及 ng-overview 分组，反射创建组件以观察“组件尚不存在”的失败，测试实际日期/筛选/菜单/卸载行为而非只检查类名。
- [x] 沿用既有 annotation/interaction 回归，适配新组件内部 NameScope，不注册全局别名。

## Task 2：独立视图和宿主接入

- [x] 将原面板和 NG 私有资源原样迁入组件，合并共享主题，保留自动化名称。
- [x] 组件负责控件交互，复用已有 Model；宿主用事件处理查询、返回、打开、复制，检查会话身份。
- [x] 把卡片定位交给组件，宿主只负责选择下一批次和状态文案；卸载取消查询与后台校准。
- [x] 专项通过；检查主类不再直接访问 NG 子控件。

## Task 3：完整验证与交接

- [x] Release 全解决方案构建，212 项完整冒烟、完整 WPF 窗口回归串行执行。
- [x] 独立只读审查本阶段变更，必要时修复后重新验证。
- [x] 更新 AGENTS 的测试分组、阶段计划、路线文档和 NEXT_AGENT，报告验证与限制。

## 结果与决策记录

2026-12-08 完成。本阶段结果：

- 新增 NgOverviewView（代码约 153 非空行，XAML 301 非空行），承接控件交互与局部样式；主文件由本阶段开始时约 1592 非空行降至 1504，主 XAML 迁出 280 行左右。行数只作范围说明，验收重点是职责及依赖边界。
- 面板仅发出查询、返回和带完整批次/会话版本的打开/复制事件，不直接调用网络或持有浏览器。查询继续由宿主调用已有 Model，连接与导航身份检查保留。
- 每组件独立筛选组，避免同窗口多实例互相取消选中；菜单创建时捕获会话版本，重连后旧菜单不执行；卸载取消查询和后台校准，迟到结果不能恢复旧数据。
- 定位操作移入组件，主窗口只选下一批次并展示状态。保留集合/日期容器复用、跨日展开、滚动、焦点及 Enter 打开行为。
- 新 XAML 链接至远程客户端与服务端，独立组件不依赖宿主 NG 私有资源；测试按子 NameScope 查控件，无宿主别名桥接。

实际验证：

- 新 ng-overview 专项先观察到组件无法独立创建的失败，随后全部交互检查通过，日志 `artifacts/stage-9-ng-red.log`、`stage-9-ng-green.log`。
- `dotnet build .\FileTransfer.sln -c Release -v quiet`：0 警告、0 错误，含共享源码两端编译。
- annotation、interaction 专项通过，日志 `artifacts/stage-9-annotation.log`、`stage-9-interaction.log`，覆盖实际 NG 标注/复制、计数、日期、提交后定位及服务端共用表单。
- `dotnet run --project .\Transfer.SmokeTests -c Release --no-build`：212 项通过，日志 `artifacts/stage-9-smoke.log`。
- `dotnet run --project .\Transfer.WindowTests -c Release --no-build`：完整 WPF 回归退出码 0，含新独立组件与既有功能，日志 `artifacts/stage-9-wpf.log`。窗口测试始终串行执行。
- 独立只读审查未发现确凿值得修复的问题；文档链接、git diff --check 与新增文件行尾空白检查通过。

保留当前工作区是为了在上一阶段未提交成果上继续用户授权重构；不另建缺少这些更改的空白 worktree。没有提交、推送、发版、修改版本/线上/协议，也未实施第六、七阶段或目录树拆分。RemoteBrowser 的其他职责后续按用户新指令单独推进。
