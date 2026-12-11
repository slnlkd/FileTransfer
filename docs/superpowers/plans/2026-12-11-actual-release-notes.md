# 按实际改动生成更新说明

用户要求替换按文件路径套用通用文案的逻辑。采用本地 Git 证据，不接入外部生成服务，不向客户展示源码路径、测试或维护文档清单。

设计：匹配本次三段版本的草稿始终优先（包括干净仓库）。新清单记录 sourceCommit/sourceDirty，仅在前包源码干净且提交可用时用该提交至 HEAD 的提交范围；旧包没有基线或基线带未提交修改时退回最近一次提交。提交正文支持 `Release-Note:` 行作为客户摘要，没有时使用提交标题。只触及测试、文档、配置的提交不作为产品功能，不继续向更早历史查找以免重复旧版功能。未提交改动仅在完整 XAML 前后对比确认新增/移除具名控件、且无其他无法归纳的修改时生成入口变化；补辅助名称或改名不能冒充新增入口。不能可靠描述的代码变化要求填写版本草稿，禁止继续生成固定泛话。版本草稿、包清单内容均不执行为命令。

改动边界：`ReleaseNotesGenerator` 承担证据读取与摘要，`LocalReleaseBuilder.GenerateNotesAsync` 保留入口；发布脚本仅为新包增加可选源码元数据，旧清单可继续使用。不改已有包、线上及发布指针。不提交或推送。

- [x] 在临时真实 Git 仓库覆盖匹配草稿（干净/脏）、提交正文/范围、文档测试过滤、无基线、staged/unstaged/untracked/rename 的真实界面差异、未知代码拒绝、取消与秘密配置过滤，先观察失败。
- [x] 替换生成器并为新包记录源码元数据。
- [x] Release 构建、client-services 专项、完整冒烟与串行完整 WPF 回归；不构建正式更新包。
- [x] 只读审查、更新计划和交接，报告运行中旧客户端需加载新构建。

实施记录：独立审查指出辅助名称被误当新入口、合并提交遗漏、未暂存纯搬迁被当新增/删除，均补充失败用例后修正。具名控件变化需完整 XML 对比验证无其他残留改动；合并提交有产品变更时采用明确的 Release-Note，否则要求草稿；未暂存搬迁按相同扩展名及完整内容配对，支持 LF/CRLF。旧包 2.2.12 及发布指针未修改。本次脚本仅做语法和实际 HEAD/dirty 元数据片段检查，不执行 self-contained 打包。

最终验证：Release 全解决方案构建 0 警告/0 错误（`artifacts/actual-notes-build.log`）；client-services 专项退出 0（`artifacts/actual-notes-client-services.log`）；修复全部审查项后重跑完整冒烟 225 项通过（`artifacts/actual-notes-smoke.log`），完整 WPF 回归退出 0（`artifacts/actual-notes-windows.log`）。红灯证据为 `actual-notes-red.log`、`actual-notes-review-red.log`、`actual-notes-move-red.log`。最初的脚本片段验证命令错误地对 ScriptBlock 使用加法，修正验证命令后语法及实际元数据片段通过，不影响发布脚本自身。

后续用户现场输入 `2.3`，因草稿还绑定 `2.2.13` 导致无法生成说明，已将核对后的草稿绑定至规范化版本 `2.3.0`，不修改已有包。错误提示现包含真实目标/草稿版本及正确的首行，新增实际版本归一化和草稿采用检查。最新验证为 `artifacts/release-notes-version-build.log`、`artifacts/release-notes-version-window.log`；本次局部提示改动只执行 Release 构建和 client-services 专项。
