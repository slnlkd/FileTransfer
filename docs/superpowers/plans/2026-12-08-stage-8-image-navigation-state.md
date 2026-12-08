# 第八阶段：抽离 ImageViewer 导航与筛选状态

开始日期：2026-12-08

## 本轮范围

1. **新增 `Shared/Viewers/ImageNavigationState.cs`**：
   - 集中管理图片列表、当前索引（`CurrentIndex`）、`OnlyAnnotated` 筛选开关以及相邻图片查找逻辑（`FindAdjacentIndex`、`CanMovePrevious`、`CanMoveNext`、`TrySetIndex`）。
2. **改造 `Shared/ImageViewer.cs`**：
   - 将原散落的 `images`、`index`、`onlyAnnotated` 及 `FindAdjacentImage` 替换为 `ImageNavigationState` 实例。
   - 控件交互、确认弹窗（`ConfirmDiscard`）、缩放、鼠标拖拽和 `ShowCurrentAsync` 保留在 `ImageViewer` 中。
3. **补充状态行为测试**：
   - 在 `Transfer.WindowTests/ViewerStateChecks.cs` 中补充 `ImageNavigationState` 的无窗口行为检查（越界、相邻查找、`OnlyAnnotated` 筛选跳过与空匹配）。
4. **验证**：
   - 执行 Release 全解决方案构建，验证 `RemoteFiles.Client`、`Transfer.Client` 与 `Transfer.WindowTests` 均编译通过。

## 实际结果与验证

- 已新增 `Shared/Viewers/ImageNavigationState.cs`，封装 `Images`、`CurrentIndex`、`OnlyAnnotated`、`FindAdjacentIndex`、`CanMovePrevious`、`CanMoveNext` 与 `TrySetIndex`。
- `Shared/ImageViewer.cs` 已接入 `ImageNavigationState`，保留控件交互、确认弹窗、缩放与鼠标拖拽。
- `Transfer.WindowTests/ViewerStateChecks.cs` 已补充 `ImageNavigationState` 无窗口行为检查。
- 第二闭环：新增 `Shared/Viewers/ImageThumbnailService.cs`，将缩略图并发信号量、加载去重、缓存与解码逻辑从 `Shared/ImageViewer.cs` 抽离，并在 `ViewerStateChecks.cs` 中补充去重、缓存命中与释放后禁止加载的行为检查；`ImageViewer.Closed` 已补全 `thumbService.Dispose()`。
- 第三闭环：新增 `Shared/Viewers/ImageZoomState.cs`，封装 `Zoom`、`FitMode`、缩放边界 `Clamp`、适应窗口比例计算与百分比解析，并在 `ViewerStateChecks.cs` 中补充对应检查。
- 其他闭环：已抽离图片/原文件双格式复制（ImageClipboardHelper）、模板（ImageViewerTemplates）、窗口按钮与菜单（ImageViewerChrome）、标注侧栏（ImageAnnotationSidebar）、目录面包屑（PathBreadcrumbHelper）、树节点同步（RemoteTreeHelper）与浏览器菜单（BrowserMenuHelper）；窗口测试辅助代码移入 RemoteWindowChecks.Helpers.cs。
- 收尾修正：缩略图先取消，再等待活动/排队任务退出后释放同步资源，忽略关闭后的迟到故障和缓存回填；用失败用例复现原 ObjectDisposedException，修复后 viewer-state 专项通过。
- 收尾修正：窗口实际调用 ImageZoomState 的比例计算、解析、格式化与范围钳制，删除旧缩略图辅助方法；保留原比例下限行为，拒绝 NaN/Infinity。
- 收尾修正：ImageAnnotationSidebar 为视图组件，提供 View/List、筛选呈现方法和事件；确认、写入保护、导航编排留在窗口，删除大量跨文件状态回调。
- 最终 Release、完整冒烟与完整 WPF 回归结果见 [收尾计划](2026-12-08-refactoring-closeout.md)。未进行生产数据性能验证，也未实现数据库分页。
