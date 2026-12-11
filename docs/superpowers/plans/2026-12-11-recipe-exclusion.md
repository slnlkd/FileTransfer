# RecipeNo 反向筛选实施计划

**目标与已确认设计：** 输入框右侧增加紧凑 `≠` 图标开关，与清除按钮并排。普通模式忽略大小写包含匹配；开启后排除包含输入内容的记录，琥珀色高亮、提示“排除匹配的 RecipeNo”。切换自动查询，空输入禁用，重置关闭。

**实现：** 只修改客户端窗口和 NgImageExportViewModel。查询仍从服务端读取未按 Recipe 筛选的数据，在客户端按行筛选后进行原有批次去重与 Recipe 分目录导出；不改变协议或 SQL。QueryAsync 增加可选 excludeRecipe 参数，调用时捕获本次模式，保留现有取消与迟到结果检查。

**边界：** 同批多 Recipe 仅保留符合条件的行；无 Recipe 的行在反向筛选时仍可导出，使用原无 Recipe 的目录结构。保留已有工作区更改，不提交、发布或操作运行中的程序。沿用现有主题和键盘焦点资源。

- [x] 补充真实窗口/本地 TCP 检查，先观察开关缺失失败。
- [x] 实现图标、清除/重置/空输入行为和客户端排除筛选。
- [x] 检查正反筛选、大小写、空值、多 Recipe 同批、实际导出目录和重置；运行 Release 构建与 ng-export 专项。
- [x] 审阅差异，更新本计划和 docs/NEXT_AGENT.md 的实际结果。

验证范围按本地筛选与局部交互执行，不变更服务端、数据库和网络协议。用户已明确“可以 执行”，在当前工作区直接实施，不额外确认或提交。

## 实际结果

- `ExcludeRecipeButton` 使用 CheckBox 的切换语义和紧凑自定义图标模板，保留焦点样式、辅助名称及禁用时悬停说明；选中边框与图标使用 AnnotationActionBrush。清除按钮与开关并排，输入区预留宽度。
- 开关点击复用现有 FilterChanged 调度，立即自动查询并取消旧请求，等待结果时保留旧统计且禁止导出。文本仍 500ms 防抖，清空/纯空格时取消选中并禁用，重置一次性恢复普通模式。
- ViewModel 使用可选参数捕获查询模式，在按批次去重前进行逐行包含/排除筛选。反向模式下空 Recipe 也属于不匹配记录；仅含空 Recipe 的批次走原无 Recipe 目录导出，避免统计存在但下载为空。
- 红灯日志 `artifacts/recipe-exclusion-red.log` 为缺失反向开关的预期失败。最终 Release 构建 0 警告/0 错误（`artifacts/recipe-exclusion-build.log`），ng-export 专项退出 0（`artifacts/recipe-exclusion-window.log`）。本地真实 TCP 检查覆盖正反匹配、大小写、空白、无匹配、同批多 Recipe 及实际文件输出；窗口检查覆盖模式切换自动查询/禁止旧数据导出及重置，原取消/过期结果用例通过。
- 未执行现场 Oracle 查询、未生成客户端包、未提交或发布。
- 独立只读审查发现同批混合空 Recipe/R2 时空 Recipe 目录丢失，已增加实际输出检查并观察失败（`artifacts/recipe-exclusion-mixed-red.log`），修复为反向模式保留空 Recipe 标记、导出映射为无 Recipe 目录，Recipe 数仍只统计非空名称；随后重跑上述最终构建和专项均通过。
