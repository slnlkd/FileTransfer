# 客户端轻量化 · 第十至十二阶段

## 第十二阶段 · Rust 图片原型验证

**结论：保留 C# 生产路径。** 原生大图解码的单项收益没有转化为本次普通浏览的整体收益。切批中位数较低，但高分位耗时和最坏内存仍然偏高。先单独定位侧栏和表单重建、字典读取、图片与渲染资源的耗时和释放。该结果只适用于本原型和数据集。

| 窗口指标 | 第十一阶段 C# | 第十二阶段 Rust 原型 |
|---|---:|---:|
| 首图 | 90 ms | 113 ms |
| 100 张累计 | 730 ms | 671 ms |
| 500 张累计 | 2,801 ms | 3,111 ms |
| 500 张时累计进程 CPU | 10,281 ms | 10,703 ms |
| 500 张时私有内存 / 工作集 | 371.0 / 457.9 MiB | 398.9 / 484.5 MiB |
| 500 张时托管估计 / 第 2 代 GC 次数 | 31.2 MiB / 51 | 25.2 MiB / 28 |
| 普通关窗后 30 秒私有内存 | 250.1 MiB | 360.6 MiB |
| 切批中位 / P95，共 30 次 | 113 / 182 ms | 102.5 / 188 ms |
| 标注关窗后 30 秒私有内存 | 238.6 MiB | 267.5 MiB |
| 三轮私有内存采样峰值 | 722.8、406.5、723.6 MiB | 436.6、459.5、767.1 MiB |

对照采用第十一阶段既有三轮结果，Rust 另外串行跑三轮，均为同机同数据，未随机交错。各指标取三轮中位数，峰值和 30 次切批分位数另列。CPU 从进程启动累计，含目录、报表等前序工作。三轮普通浏览均读取 500 次、88,536,500 字节。原型三轮累计浏览分别为 3,211、3,111、2,973 ms。窗口还会从已缓存的大图直接生成缩略图，此路径计数中位从 1 次升至 97 次，应关注后台缩略图和主图同时就绪时的重复处理。

原生大图 / 缩略图 / 释放计数分别为 522 / 555 / 1,077、522 / 555 / 1,077、522 / 553 / 1,075。成功返回的 3,229 个图像句柄均执行释放。最后一轮切批未等所有后台缩略图完成，计数包含换批取消的影响。[现有 CSV](2026-12-16-window-baseline.csv)增加 phase 12 的 72 行，三阶段共 216 行。

原型代码、调用桥接和测试开关已移除。本节仅留作历史对照，后续整体重构时重新设计。

### 同图解码对照

在独立测试服务进程内，使用窗口基线的同一份 JPEG，交替执行两条路径。预热 10 次后各取 100 次，以下单位为毫秒。中位取排序后第 50 个值，P95 取第 95 个值。复制列包含位图建立、冻结与释放，已包含在 Rust 总耗时内。

| 输出 | WPF 中位 / P95 | Rust 中位 / P95 | 复制与释放中位 | 每通道平均 / 最大绝对误差 |
|---|---:|---:|---:|---:|
| 512 × 384 | 2.421 / 3.650 | 2.071 / 3.446 | 0.201 | 0.393 / 5 |
| 160 × 120 | 1.792 / 3.083 | 3.789 / 5.315 | 0.053 | 9.905 / 56 |

尺寸一致，像素并不相同。误差在转为 RGB24 后逐通道计算，范围 0–255，以 WPF 输出为参照，并非独立画质评分。Rust 缩略图使用全尺寸 JPEG 解码后再做三角滤波缩放，与 WPF 指定 DecodePixelWidth 的执行路径不同。这里比较的是这两种实现。

## 第十一阶段 · 结果

在相同的回环服务、固定数据集与屏幕外 WPF 场景下，新旧版本各三轮。下表采用中位数，内存为客户端私有 MiB。[原始 CSV](2026-12-16-window-baseline.csv)按 phase 10 和 11 区分，两个阶段各 72 条。

| 测量点 | 第十阶段 | 第十一阶段 |
|---|---:|---:|
| 启动至主窗空闲 | 804 ms | 816 ms |
| 空闲 30 秒 | 117.1 | 116.6 |
| 首图 | 137 ms | 90 ms |
| 浏览 100 张 | 424.5 | 366.5 |
| 浏览 500 张 | 798.4 | 371.0 |
| 浏览 500 张累计耗时 | 5,438 ms | 2,801 ms |
| 读取次数和传输量 | 1,000 次 / 168.9 MiB | 500 次 / 84.4 MiB |
| 普通关窗 30 秒后 | 768.7 | 250.1 |
| 第 10 次切批后 | 583.4 | 515.9 |
| 标注关窗 30 秒后 | 390.1 | 238.6 |
| 30 次切批中位 / P95 | 93.5 / 131 ms | 113 / 182 ms |

三轮均为 500 次读取。浏览 500 张的私有内存下降 53.5%，累计耗时下降 48.5%，托管估计中位从 151.5 降至 31.2 MiB。三轮整个流程私有内存采样峰值为 722.8、406.5、723.6 MiB。第一、三轮峰值出现在连续切批阶段。普通浏览和连续标注仍高于 350、400 MiB 的讨论目标，切批时延也变长。下一次分析应分别计时批次请求、重建侧栏、字典加载、解码和 WPF 渲染，未确认具体原因。

Release 构建、viewer-state、完整冒烟 225 项、完整 WPF 回归和三轮基线全部通过。没有改变版本、打包或部署。自动审批拒绝递归清理本轮测试副本，约 104 MiB 留在 artifacts/stage10-ui-16325a9b-e3f6-4aba-a303-2e3888d29306。

### 实施范围

1. 同一批次按路径共享原图请求，短期复用压缩数据，隔离取消及迟到结果。
2. 限制解码图片和缩略图预算，淘汰时解除列表项引用，换批及关窗释放资源。
3. 验证按需重载、取消与失败重试，串行跑窗口测试和三轮相同基线，同时验证 Release 和完整冒烟。
4. 合并历史计划至路线图，保留现有交接、阶段记录和对照数据，不进入 Rust 阶段。

### 快速核对

| 资源 | 当前策略 | 验证要点 |
|---|---|---|
| 压缩原图 | 同一批次按路径合并读取。按到达顺序保留最近 32 项，同时不超过 12 MiB，单个超限仅共享在途请求 | 取消一个等待者不影响其他消费者，全部退出时取消传输。旧结果不覆盖新请求，失败可重试。 |
| 解码大图 | LRU 从 200 调至 48 MiB，保留相邻预取 | 预算按宽 × 高 × 4 估算，当前显示、正在解码和 WPF 渲染资源单独占用。 |
| 缩略图 | LRU 最多 96 张。复制缩小后的像素，淘汰或释放时清空对应列表项引用 | 不持有大图或 JPEG 流。滚回已淘汰项按需重载。 |
| 切批和关窗 | 释放该批的三个缓存，清除主图，关闭时停止缩略图计时器 | 不在业务代码强制 GC，不把进程占用全部当作托管堆。 |

未更改服务器协议、图片复制入口、界面和发布包。超出复用窗口、回滚到较远位置或单图过大时仍可重新下载，不能把本地 500 次读取当作任意现场数据的保证。

## 第十阶段

目标是判断图片浏览时哪些引用可能延长大图生命周期，为是否修改缓存和引入 Rust 提供对照。保留 C#、WPF、Oracle、现有协议和部署方式。本轮只更新文档和执行隔离测量。

- [x] 记录工作区、进程采样与已有包体积，区分进程、程序集和发布包。
- [x] 使用现有图片服务对比无缩略图、独立解码缩略图和从大图生成缩略图，检查淘汰与释放。
- [x] 记录实测值、复现步骤、未覆盖场景和后续决策条件，更新路线及交接。
- [x] 三轮独立窗口进程串行完成，保存[72 个阶段采样点](2026-12-16-window-baseline.csv)。Release 全解决方案与隔离副本构建通过，均为 0 警告、0 错误。复现脚本以 BuildOnly 重新构建，对照 7 个涉及测量的源码文件与实验副本一致。未执行完整窗口回归或冒烟。

## 实测记录（2026-12-16）

基于 0bf3b27 加工作区已有 NG 日期调整。当前客户端文件版本 2.2.0.0，采样私有内存约 740 MiB、工作集 847 MiB，无法由进程计数判断其中图片占比。另查本地 2.3.0 客户端 ZIP 为 63.0 MiB，条目展开合计 141.4 MiB。自包含包包含 .NET 和 WPF，增加 Rust DLL 仍需保留这些依赖。两组数据不能当作同一版本的启动测量。

### 对照实验

每种模式各启动两个独立 Release 进程。相同 512×384 JPEG（177073 字节）复制字节并用 500 个不同路径逐张解码，默认大图缓存 200 MiB。每次采样前强制 GC，仅用于判断引用存活情况。表中内存为进程私有 MiB，范围取两次实测最小至最大值。

| 缩略图路径 | 100 张 | 500 张 | 500 张后存活大图 | 释放缩略图后存活大图 | 两服务释放后存活大图 |
|---|---:|---:|---:|---:|---:|
| 无 | 108.1–108.9 | 274.8–275.7 | 266 | 266 | 0 |
| 单独解码 | 133.6–134.2 | 398.1–398.9 | 266 | 266 | 0 |
| 从大图直接缩放 | 112.7–113.2 | 505.0–505.2 | 500 | 266 | 0 |

三组在 500 张时大图缓存均记账 199.5 MiB。第三组比无缩略图组多保留 234 张大图，仅释放缩略图服务，私有内存就降到 275.8–283.4 MiB。第二组也有额外成本，不能直接把重新下载并解码当作优化方案。释放后弱引用清零不代表进程立即归还全部内存。

实际路径见 [EnsureThumb](../../../Shared/ImageViewer.cs) 和 [CreateThumb](../../../Shared/Viewers/ImageThumbnailService.cs)。命中大图时 TransformedBitmap 持有源，缩略图字典和 ImageThumbItem.Thumbnail 均可能保留它。窗口也会提前请求邻近缩略图，实际命中比例未知。实验刻意让每张都走同一分支，未模拟窗口绑定、网络、预取或真实浏览顺序。该实验确认引用滞留机制，不能证明现场泄漏，也不能将组间差额当作客户端可节省的内存。

### 窗口基线计划

2026-12-16 本轮限定在第十阶段。将当前源码复制到独立目录，添加计数器并禁用旧配置迁移，使用回环服务、合成 JPEG 和 JSON 数据。先检查实际页数、报表行数、每次切图与换批结果，再汇总三轮。基线不写入产品、不连接现场库。保留既有 NG 日期修改。

- 同机同构建用隔离配置和本地测试端记录启动至可交互、空闲 30 秒、浏览 100/500 张、连续切批 10 次、关闭后 30 秒。独立运行至少三轮，区分冷暖启动，记录中位数和峰值。实际窗口不强制 GC。
- 分别记录工作集、私有内存、托管堆、GC 次数、CPU 时间、缩略图路径命中数、原图请求数及字节数。用相同目录测首屏和后续页，固定报表数据量测查询峰值。真实 Oracle 校验仍归第六阶段。
- 暂定讨论目标为私有内存空闲 120、普通浏览 180、单图片窗口 350、连续标注 400 MiB，指定机器启动 2 秒。待统一数据集和硬件后校准，尚未验收。

### 三轮窗口实测

| 测量点 | 第一轮 ms | 第二轮 ms | 第三轮 ms | 中位 ms | 私有内存中位 MiB | 工作集中位 MiB |
|---|---:|---:|---:|---:|---:|---:|
| 主窗口首绘后空闲 | 861 | 784 | 804 | 804 | 116.0 | 176.1 |
| 未连接空闲 30 秒 | — | — | — | — | 117.1 | 180.3 |
| 目录首屏 500 条 | 489 | 415 | 378 | 415 | 172.2 | 250.4 |
| 追加 500 条 | 311 | 270 | 233 | 270 | 173.6 | 251.8 |
| 报表首页 50 / 5,000 | 1415 | 1225 | 1056 | 1225 | 222.9 | 301.8 |
| 首张图片 | 137 | 97 | 141 | 137 | 250.3 | 335.5 |
| 顺序浏览 100 张 | 1443 | 1076 | 1088 | 1088 | 424.5 | 508.0 |
| 顺序浏览 500 张 | 5438 | 5616 | 4547 | 5438 | 798.4 | 890.6 |
| 普通图片关窗 30 秒后 | — | — | — | — | 768.7 | 863.1 |
| 第 10 次切批后 | 86 | 96 | 83 | 86 | 583.4 | 658.3 |
| 标注关窗 30 秒后 | — | — | — | — | 390.1 | 493.2 |

三轮私有内存采样峰值为 827.1、862.9、874.1 MiB，工作集采样峰值为 918.0、954.0、964.3 MiB。按进程轨迹有效样本统计，不含退出时的空记录。前两轮私有内存峰值在普通浏览期间，第三轮出现在切批阶段。30 次切批耗时中位 93.5 ms，P95 取升序第 29 个值为 131 ms，最大 168 ms。

普通关窗后的 30 秒内三轮 GC 计数都没有变化。开始切批后，托管估计值在第 2、4、6 次换批时分别降至 30 MiB 以下。后续关窗 30 秒仍有 307.0–396.3 MiB 私有内存。存在延迟回收，尚未确认剩余内存构成。禁止把工作集变化当成可回收额度，也不在产品中强制 GC。

三轮到第 500 张均为 500 次独立缩略图加载、0 次从缓存大图生成缩略图、1,000 次成功图片读取，合计 177,073,000 字节（168.9 MiB）。同一批文件只传一次为 84.4 MiB。网络数据量不能直接换算为常驻内存。前述服务对照揭示的源图引用在普通顺序浏览中没有触发。

到第 500 张时托管内存估计 150.9–152.1 MiB，累计第 2 代 GC 均为 52 次。进程私有内存还包含堆保留空间、原生图像和渲染等开销，不能把两者差值直接判为泄漏。

### 窗口采样方法

从解决方案根目录运行下列命令。需要 Windows 桌面、PowerShell 7 和 .NET 10 桌面运行时。请与其他窗口测试串行执行。

```powershell
pwsh -NoProfile -File .\Transfer.WindowTests\Performance\Measure-WindowBaseline.ps1
```

[脚本](../../../Transfer.WindowTests/Performance/Measure-WindowBaseline.ps1)复制 Git 索引中列出的源码的工作区版本，仅在副本中注入[测量代码](../../../Transfer.WindowTests/Performance/WindowBaseline.cs.txt)。源码插入点不唯一时停止。新增未跟踪业务源码时需核对副本。加 `-BuildOnly` 可只验证隔离构建。每次生成独立 artifacts 目录。每轮 CSV 记录阶段耗时、私有内存、工作集、托管内存估计（MiB）、各代累计 GC、进程累计 CPU 毫秒、从大图生成缩略图次数、独立缩略图加载次数、成功的图片请求数及图像字节数。trace 文件按约 50 ms 间隔采样，列为相对毫秒、私有字节、工作集字节，峰值只代表采样点。

本机 Core Ultra 5 225H，SDK 11.0.101，目标 net10.0-windows。先启动独立回环服务，再串行启动三个全新客户端进程。服务和客户端共用同一构建，系统文件缓存可能已热。首轮和复跑分列，不宣称重启系统后的冷启动。关闭布局恢复，将真实 WPF 窗口置于屏幕外，禁用激活，避免打断用户。启动从进程开始计至主窗 ContentRendered 后 Dispatcher 首次空闲，未测手动交互或实际屏幕帧率。

1. 主窗空闲 30 秒后连接本地服务。打开含 2,000 个空文件的目录，依次验证 500、1,000 条。报表按默认日期查 5,000 条 JSON 明细，校验首页 50 条与固定统计样本。计时含窗口初始化，无法外推 Oracle 执行计划。
2. 普通查看器按创建时间顺序调用 MoveToAsync，每张检查路径、位图更新及 UI 空闲。500 个不同文件共用上面的 JPEG 内容，耗时从构造窗口开始累计，列表已读取。停留一秒后关窗，30 秒内不强制回收。
3. 同一客户端打开另一个连续标注窗口，每批 5 张，首批后执行 10 次 SkipCurrent、AdvanceAsync 和 SwitchAnnotationBatchAsync。每次校验完整路径和首图就绪。批次历史固定为空，不模拟提交、数据库写入或鼠标点击。再次关窗等待 30 秒。该场景承接图片浏览的残留内存，不能视为独立标注启动。

首次试跑在最后采样前退出且缺少统计仓储，已排除。正式轮次改用显式关闭和固定统计样本。测试服务在后台线程运行，确保能够等待连接循环退出。

### 复现前述图片服务对照（历史）

以下代码对应第十阶段的服务。复核历史值需使用 `0bf3b27` 的两个服务源码，当前源码的缩略图容量与像素复制行为已变化。两阶段窗口比较统一使用上面的 PowerShell 脚本。

在仓库根目录执行 Release 构建后，将以下两个代码块分别存到新建的 `artifacts/lightweight-20261216/probe.csproj` 和同目录 `Program.cs`。仅链接两个现有服务，不读取现场文件。控制台各列为阶段、大图缓存 MiB、存活大图数、私有 MiB、工作集 MiB、累计加载毫秒（不含采样）。此程序串行执行，不能用于并发或真实 UI 时延结论。

```xml
<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><TargetFramework>net10.0-windows</TargetFramework><OutputType>Exe</OutputType><UseWPF>true</UseWPF><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup>
<ItemGroup>
<Compile Include="../../Shared/Viewers/ImageLoadingService.cs;../../Shared/Viewers/ImageThumbnailService.cs"/>
<Reference Include="Serilog"><HintPath>../../RemoteFiles.Client/bin/Release/net10.0-windows/Serilog.dll</HintPath></Reference>
</ItemGroup>
</Project>
```

```csharp
using RemoteFiles.Desktop;
using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Runtime.CompilerServices;

class Probe {
    static readonly List<WeakReference> refs = new();
    static readonly Process proc = Process.GetCurrentProcess();
    static readonly Stopwatch sw = new();
    static byte[] jpeg = null!;
    static Task<byte[]> Read(string path, CancellationToken ct) => Task.FromResult(jpeg.ToArray());
    static void Sample(string stage, ImageLoadingService loader) {
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        proc.Refresh();
        Console.WriteLine($"{stage} {loader.CachedBytes/1048576d:F1} {refs.Count(r=>r.IsAlive)} {proc.PrivateMemorySize64/1048576d:F1} {proc.WorkingSet64/1048576d:F1} {sw.ElapsedMilliseconds}");
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Load(string path, string mode, ImageLoadingService loader, ImageThumbnailService thumbs) {
        var image = loader.GetAsync(path).GetAwaiter().GetResult();
        refs.Add(new WeakReference(image));
        if (mode=="source") thumbs.SetCached(path, ImageThumbnailService.CreateThumb(image));
        if (mode=="decode" && thumbs.TryBeginLoad(path)) _ = thumbs.LoadAsync(path).GetAwaiter().GetResult() ?? throw new Exception();
    }
    [STAThread] static void Main(string[] args) {
        var pixels = new byte[512*384*3];
        new Random(42).NextBytes(pixels);
        var encoder = new JpegBitmapEncoder { QualityLevel=75 };
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(512,384,96,96,PixelFormats.Bgr24,null,pixels,512*3)));
        using var stream = new System.IO.MemoryStream();
        encoder.Save(stream); jpeg=stream.ToArray();
        Console.WriteLine($"{args[0]} {jpeg.Length}");
        using var loader = new ImageLoadingService(Read, cacheLimit: 200L * 1024 * 1024);
        using var thumbs = new ImageThumbnailService(Read);
        Sample("start",loader);
        for(int i=1;i<=500;i++){
            sw.Start(); Load(i.ToString(),args[0],loader,thumbs); sw.Stop();
            if(i==100 || i==500) Sample(i.ToString(),loader);
        }
        thumbs.Dispose(); Sample("dropThumbs",loader);
        loader.Dispose(); Sample("dropBoth",loader);
        GC.KeepAlive(thumbs); GC.KeepAlive(loader);
    }
}
```

```powershell
dotnet build .\artifacts\lightweight-20261216\probe.csproj -c Release -v quiet
1..2 | ForEach-Object {
    foreach ($mode in 'none','decode','source') { dotnet .\artifacts\lightweight-20261216\bin\Release\net10.0-windows\probe.dll $mode; if ($LASTEXITCODE) {throw 'probe failed'} }
}
```
