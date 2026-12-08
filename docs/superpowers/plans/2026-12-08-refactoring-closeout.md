# 重构收尾 Implementation Plan

**Goal:** 完成审查指出的生命周期、实际接入、发布说明、配置跟踪和交接缺口，不扩展到数据库分页或新架构阶段。

**Architecture:** 沿用 UI 上下文串行状态及现有构造函数注入。缩略图服务先取消任务，活动任务结束后释放同步资源；缩放规则由状态类统一提供。侧栏仅负责控件与过滤呈现，主窗口负责确认与导航编排，通过事件衔接。

**Spec:** 用户“完成收尾”、上次审查的五项结果、AGENTS.md。

## 范围与决策

- 保留全部已有未提交重构，不发版、不提交推送、不改线上，不停止用户调试进程。
- 发布说明：仅使用首行为 `适用版本: <本次版本>` 的草稿正文；不匹配或无草稿时按实际 Git 变更的功能区域生成简短摘要，不向客户列源码路径。无更改时仍取最近一次提交说明。版本限定避免无版本的历史长草稿反复混入。
- 项目 2.2.0 是源码基线，发布包 2.2.2 是独立构建版本；本轮不增版或覆盖既有包。更新判断继续读自身程序集，不以同步数值掩盖旧进程。
- publishing.json 只停止索引跟踪，保留本机文件、项目可见性及不分发设置。

## 任务与验证

- [x] 在 ViewerStateChecks 增加加载中关闭、排队取消、关闭后迟到故障/结果和防回填检查，先观察失败再修复。
- [x] 在 ClientServiceChecks 用独立临时 Git 仓库检查实际 staged/unstaged/untracked 更改、版本草稿、旧草稿排除、干净仓库回退和取消，先观察失败。
- [x] 修复缩略图生命周期，接通缩放计算/格式化/解析，删除旧重复辅助方法。
- [x] 侧栏改为视图组件，公开列表、筛选呈现方法和筛选事件，移除大量状态读写回调。
- [x] 完善发布说明和本地配置跟踪；核对本机配置仍存在，项目 CopyToOutputDirectory/CopyToPublishDirectory 均为 Never，发布脚本使用全新暂存目录。
- [x] Release 构建、完整冒烟、完整 WPF 回归；检查 Git diff 与共享两端编译。
- [x] 更新第五、八阶段计划、路线文档和 NEXT_AGENT，区分历史与当前证据。

## 结果

2026-12-08 收尾完成：

- viewer-state 新用例先复现 SemaphoreSlim.Release 的 ObjectDisposedException，随后通过；迟到异常及结果均不回填缓存。
- client-services 新用例先因旧草稿/源码路径混入说明失败，修复后通过。临时 Git 对象只读属性会影响宿主清理，已在测试 finally 内恢复属性。
- `dotnet build .\FileTransfer.sln -c Release -v quiet`：0 警告、0 错误，包含共享代码两端编译。
- `dotnet run --project .\Transfer.SmokeTests -c Release --no-build`：212 项通过，日志 `artifacts/closeout-smoke.log`。
- `dotnet run --project .\Transfer.WindowTests -c Release --no-build`：完整回归通过，退出码 0；含新版发布说明、缩略图关闭、实际窗口百分比输入与非法比例恢复、标注过滤/选择及图片双格式复制，日志 `artifacts/closeout-wpf.log`。窗口测试串行执行。
- 独立只读静态审查未发现新的确凿问题；没有修改线上、发布包或项目版本。

保留限制：没有生产 Oracle/大数据性能验证；第六、七阶段未实施；自动发布摘要仅归纳变更涉及的功能区域，需要精确说明时由操作者提供版本绑定草稿并在发布窗口核对。没有提交、推送或发版。publishing.json 的索引删除是预期配置迁移，本机文件保留。

临时目录：早期失败测试留下 `Transfer.WindowTests/bin/Release/net10.0-windows/FileTransfer-window-logs-1ee4fe4a1a3e4babb5f0c52028168679`，为本轮独立临时 Git 仓库及日志。其清理命令被自动审批策略拦截，未继续尝试其他删除方式；目录不在 Git 提交范围，不影响最终回归通过。测试中的清理逻辑已修复，后续成功运行能正常清理各自临时目录。
