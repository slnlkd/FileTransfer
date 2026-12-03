# 项目协作约定

## 测试执行

- **小改动**（文案、间距、颜色、单个控件样式、局部交互、标注面板布局等）：只执行 Release 构建；必要时运行对应的窗口测试分组，不执行冒烟测试。
- **较大改动**（网络协议、存储、并发、服务端逻辑、发布流程、跨模块重构、数据库联动等）：执行 Release 构建、冒烟测试和完整 WPF 窗口回归。
- 用户明确要求跳过某项测试时，以用户要求为准。
- 回复中说明实际执行了哪些验证；未执行冒烟测试时不需要额外说明原因，较大改动才需要完整验证。

## 常用命令

```powershell
# 构建
dotnet build .\FileTransfer.sln -c Release -v quiet

# 冒烟测试（较大改动时执行）
dotnet run --project .\Transfer.SmokeTests -c Release --no-build

# 完整窗口回归
dotnet run --project .\Transfer.WindowTests -c Release --no-build

# 单个窗口测试分组
dotnet run --project .\Transfer.WindowTests -c Release --no-build -- --suite annotation
```
