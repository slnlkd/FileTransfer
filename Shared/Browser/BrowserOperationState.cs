namespace RemoteFiles.Desktop;

/// <summary>UI 上下文中的单操作互斥和取消；控件启用状态由 View 负责。</summary>
public sealed class BrowserOperationState
{
    private Operation? active;
    public bool IsBusy => active is not null;
    public Operation? TryBegin() => IsBusy ? null : active = new(this);
    public void Cancel() => active?.Cancel();
    public sealed class Operation : IDisposable
    {
        private readonly BrowserOperationState owner;
        private readonly CancellationTokenSource cancellation = new();
        private bool disposed;
        internal Operation(BrowserOperationState owner) { this.owner = owner; Token = cancellation.Token; }
        public CancellationToken Token { get; }
        internal void Cancel() { if (!disposed) cancellation.Cancel(); }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (ReferenceEquals(owner.active, this)) owner.active = null;
            cancellation.Dispose();
        }
    }
}
