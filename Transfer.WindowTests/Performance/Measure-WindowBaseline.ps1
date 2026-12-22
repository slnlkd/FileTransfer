#requires -Version 7.0
# 在仓库根目录用独立 pwsh -File 运行。只对一次性源码副本注入测量点。
# 依赖桌面会话，和其他窗口回归串行执行。不会使用打包配置或现场数据库。
param([switch]$BuildOnly, [switch]$FirstPageOnly)
$ErrorActionPreference='Stop'
$root=(Get-Location).Path
if ($root -ne (Resolve-Path "$PSScriptRoot/../..").Path) { throw '请在解决方案根目录运行' }
$dir=Join-Path $root ('artifacts/stage10-ui-'+[guid]::NewGuid())
New-Item -ItemType Directory -Path $dir -ErrorAction Stop | Out-Null
$sources = git -c core.quotePath=false ls-files --cached --others --exclude-standard -- RemoteFiles.Client Shared Transfer.Core Local/NgFilter/RemoteBrowser.NgFilter.cs
if ($LASTEXITCODE) { throw '无法枚举测试源码' }
foreach($file in $sources){
    if([IO.Path]::IsPathRooted($file) -or $file.Split('/') -contains '..'){throw "异常源码路径"}
    if($file -notmatch '\.(cs|csproj|xaml|ico)$|^Shared/logging.json$'){continue}
    $target=Join-Path $dir $file
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target)) | Out-Null
    [IO.File]::Copy((Join-Path $root $file),$target)
}
Set-Content "$dir/Directory.Build.props" '<Project><PropertyGroup><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><LangVersion>12</LangVersion></PropertyGroup></Project>'
function Update-ProbeSource($path,$before,$after){
    $path=Join-Path $dir $path
    $source=[IO.File]::ReadAllText($path)
    if($source.IndexOf($before,[StringComparison]::Ordinal) -lt 0 -or
       $source.IndexOf($before,[StringComparison]::Ordinal) -ne $source.LastIndexOf($before,[StringComparison]::Ordinal)){
       throw "探针插入点已变化，请检查 $path 中的 $before"
    }
    [IO.File]::WriteAllText($path,$source.Replace($before,$after))
}
Update-ProbeSource Transfer.Core/Remote/RemoteFileService.cs 'IPAddress.Any' 'IPAddress.Loopback'
Update-ProbeSource Transfer.Core/Remote/RemoteFileClient.cs 'public async Task<byte[]> ReadImageAsync' 'public static long Requests,Bytes; public async Task<byte[]> ReadImageAsync'
Update-ProbeSource Transfer.Core/Remote/RemoteFileClient.cs 'log.Information("图片获取成功' 'Interlocked.Increment(ref Requests); Interlocked.Add(ref Bytes,bytes.Length); log.Information("图片获取成功'
Update-ProbeSource Shared/ImageViewer.cs 'var thumb = ImageThumbnailService.CreateThumb(full);' 'ProbeHits++; var thumb = ImageThumbnailService.CreateThumb(full);'
Update-ProbeSource Shared/ImageViewer.cs 'private void EnsureThumb(ImageThumbItem item)' 'public static int ProbeHits,ProbeLoads; public bool Ready => image.Source!=null && !batchTransitioning; public object? CurrentBitmap => image.Source; private void EnsureThumb(ImageThumbItem item)'
Update-ProbeSource Shared/ImageViewer.cs 'item.Failed = false;' 'ProbeLoads++; item.Failed = false;'
Update-ProbeSource Shared/RemoteBrowser.xaml.cs 'private Task NavigateAsync(' 'public int ProbeCount => navigation.Entries.Count; public Task ProbeMore()=>LoadMoreAsync(); public Task NavigateAsync('
Update-ProbeSource RemoteFiles.Client/App.xaml.cs 'string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);' 'string localAppData = ""; if(e.Args.Contains("server")) { Task.Run(Probe.Server).GetAwaiter().GetResult(); Shutdown(); return; }'
Update-ProbeSource RemoteFiles.Client/App.xaml.cs 'MainWindow.Show();' 'ShutdownMode=ShutdownMode.OnExplicitShutdown; Probe.Place(MainWindow); MainWindow.ContentRendered += Probe.Run; MainWindow.Show();'
Update-ProbeSource Transfer.Core/Remote/Annotations.cs 'public sealed class JsonAnnotationRepository : IAnnotationRepository' 'public sealed class JsonAnnotationRepository : IAnnotationRepository, IAnnotationStatisticsRangeRepository'
Update-ProbeSource Transfer.Core/Remote/Annotations.cs 'private sealed record Document(RemoteDictionary?' 'public Task<RemoteAnnotationStatistics[]> ReadStatisticsAsync(DateTime start, DateTime endExclusive, CancellationToken ct) => Task.FromResult(new RemoteAnnotationStatistics[]{new("616",5000,0)}); private sealed record Document(RemoteDictionary?'

Copy-Item -LiteralPath "$PSScriptRoot/WindowBaseline.cs.txt" -Destination "$dir/RemoteFiles.Client/Probe.cs"
dotnet build "$dir/RemoteFiles.Client" -c Release -v quiet
if ($LASTEXITCODE) { throw '隔离构建失败' }
if ($BuildOnly) { Write-Output $dir; return }

# 子进程继承当前环境。在脚本返回时恢复调用者的环境。
$previous=@{}
foreach($name in 'PROBE_DIR','ROUND','PROBE_FIRST_PAGE','FILETRANSFER_DISABLE_LAYOUT','FILETRANSFER_LOG_DIRECTORY'){
       $previous[$name]=[Environment]::GetEnvironmentVariable($name)
}
try {
    $exe = Join-Path $dir 'RemoteFiles.Client/bin/Release/net10.0-windows/FileTransfer.Client.exe'
    $env:PROBE_DIR = (New-Item -ItemType Directory -Path (Join-Path $dir 'run')).FullName
    $env:PROBE_FIRST_PAGE = if ($FirstPageOnly) { '1' } else { '0' }
    $env:FILETRANSFER_DISABLE_LAYOUT = '1'
    $env:FILETRANSFER_LOG_DIRECTORY = Join-Path $env:PROBE_DIR 'logs'
    Write-Output "测试数据与 CSV 目录 $env:PROBE_DIR"
    $server = Start-Process -FilePath $exe -WorkingDirectory $dir -ArgumentList server -WindowStyle Hidden -PassThru
    try {
        for ($i=0; $i -lt 120 -and !(Test-Path "$env:PROBE_DIR/port"); $i++) {
            if ($server.HasExited) { throw '测试服务提前退出' }
            Start-Sleep -Milliseconds 250
        }
        if (!(Test-Path "$env:PROBE_DIR/port")) { throw '测试服务启动超时' }
        foreach ($round in 1..3) {
            $env:ROUND = "$round"
            $client = Start-Process -FilePath $exe -WorkingDirectory $dir -WindowStyle Hidden -PassThru
            $watch = [Diagnostics.Stopwatch]::StartNew()
            $trace = [IO.StreamWriter]::new("$env:PROBE_DIR/trace$round.csv")
            try {
                while (!$client.WaitForExit(50)) {
                    $client.Refresh()
                    if ($client.HasExited) { break }
                    $trace.WriteLine("$($watch.ElapsedMilliseconds),$($client.PrivateMemorySize64),$($client.WorkingSet64)")
                    if ($watch.Elapsed.TotalSeconds -gt 200) { throw "第 $round 轮客户端超时" }
                }
            } finally { $trace.Dispose() }
            $rows = Get-Content "$env:PROBE_DIR/$round.csv"
            if ($client.ExitCode -ne 0 -or $rows[-1] -notlike $(if ($FirstPageOnly) { 'page16,*' } else { 'batchClosed30,*' })) { throw "第 $round 轮采样不完整" }
            Write-Output "第 $round 轮采样完成"
        }
    } finally {
        Set-Content "$env:PROBE_DIR/stop" 'stop'
        if (!$server.WaitForExit(10000)) { throw '测试服务退出超时' }
    }
} finally {
    foreach ($name in $previous.Keys) { [Environment]::SetEnvironmentVariable($name, $previous[$name]) }
}
