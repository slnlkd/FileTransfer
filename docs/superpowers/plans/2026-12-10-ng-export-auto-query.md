# NG 导出筛选自动查询与重置

用户已确认：日期/机型变更自动查询，文本停止输入 500 毫秒后查询，Enter 立即查询；保留上次统计，更新期间禁用导出；查询按钮作为刷新，旁边加重置（昨天、全部机型、空机台/Recipe，保留导出目录）。

实施范围：`NgImageExportWindow.xaml/.xaml.cs` 的输入调度、取消和请求身份校验。复用现有 ViewModel 查询，不更改协议、下载和统计去重。筛选仍可在查询时修改，导出过程中禁用。失败/取消保留旧统计并标明未更新，禁止用旧条件导出。

- [x] 调整刷新和重置入口，文本 Enter 行为。
- [x] 实现防抖、查询取消及迟到结果拒绝；重置合并为一次查询。
- [x] 验证实际查询交互、取消、失败保留和关闭边界；执行 Release 构建。
- [x] 更新交接，生成独立测试客户端并核对程序集和完整性标签。

不自动提交、推送或发布；不操作用户现有 VS 或测试进程。

## 实际结果

- 日期/机型通过 Dispatcher 调度立即查询（合并同一事件回合的更新），文本 500ms 防抖，Enter/刷新立即查询。重置恢复昨天、全部机型、空机台和 Recipe，保留目录，并抑制逐字段的重复查询。
- 查询使用独立取消令牌和请求版本，查询期间筛选仍可修改；导出仍互斥。旧统计在更新、失败和取消时保留，只有当前查询成功后才允许导出。窗口关闭取消定时和网络请求，断线后不发起新查询。原位状态和流光布局保留。
- 新增真实窗口专项 `ng-export`（`Transfer.WindowTests/NgImageExportWindowChecks.cs`，完整回归也纳入），本地 TCP 模拟服务验证自动查询、防抖、Enter 无重复、重置只请求一次且保留目录、取消/关窗连接释放、失败保留统计、旧请求不得回填。首次测试因错误期待 RecipeNo 向旧接口下发而失败，按现有客户端兼容筛选语义修正测试数据后通过，不更改协议。
- 最终 Release 全解决方案构建 0 警告/0 错误，专项退出 0；证据 `artifacts/ng-export-auto-query-build.log`、`artifacts/ng-export-auto-query-window.log`。未执行完整窗口回归或现场 Oracle 查询。
- 独立测试客户端位于 `%LOCALAPPDATA%/RPAFileTransfer-NG-Test-20261210-auto-query`，publish 退出 0（`artifacts/ng-export-auto-query-publish.log`），DLL 哈希与当前 Release 一致，EXE/DLL 无低完整性标签。未覆盖旧目录、未操作用户运行中进程、未提交或发布。
