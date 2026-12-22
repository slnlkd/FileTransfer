using System.Security.Cryptography;

namespace Transfer.Core.Remote;

/// <summary>经典版永久绑定原始 2.3.0 发布包，独立于最新版本清单。</summary>
public static class ClassicClientRelease
{
    public const string Version = "2.3.0";
    public const string FileName = "FileTransfer.Client-2.3.0-win-x64.zip";
    public const long Length = 66055492;
    public const string Sha256 = "A5212841915438075FF7FD4266691404780945AA0EC2255F4B375CE36A1B01E1";
    internal const string Command = "classic-download";
    public static RemoteUpdateInfo Info { get; } = new(Version, FileName, Sha256, Length, "");

    public static async Task<bool> VerifyAsync(Stream package, CancellationToken ct)
    {
        if (package.Length != Length) return false;
        package.Position = 0;
        var hash = await SHA256.HashDataAsync(package, ct);
        package.Position = 0;
        return Convert.ToHexString(hash) == Sha256;
    }
}
