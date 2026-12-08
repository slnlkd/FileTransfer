using Transfer.Core.Remote;

namespace RemoteFiles.Desktop;

/// <summary>
/// 管理图片浏览器的列表、当前索引与“仅看已标注”筛选导航状态。
/// </summary>
public sealed class ImageNavigationState
{
    public ImageNavigationState(RemoteEntry[] images, int initialIndex = 0)
    {
        Images = images ?? throw new ArgumentNullException(nameof(images));
        CurrentIndex = images.Length == 0 ? -1 : Math.Clamp(initialIndex, 0, images.Length - 1);
    }

    public RemoteEntry[] Images { get; }
    public int CurrentIndex { get; private set; }
    public bool OnlyAnnotated { get; set; }
    public bool HasImages => Images.Length > 0 && CurrentIndex >= 0 && CurrentIndex < Images.Length;
    public RemoteEntry CurrentEntry => Images[CurrentIndex];

    public int FindAdjacentIndex(int direction, Func<int, bool> isAnnotated)
    {
        if (direction == 0 || Images.Length == 0) return -1;
        int step = Math.Sign(direction);
        for (int target = CurrentIndex + direction; target >= 0 && target < Images.Length; target += step)
        {
            if (!OnlyAnnotated || isAnnotated(target))
                return target;
        }
        return -1;
    }

    public bool CanMovePrevious(Func<int, bool> isAnnotated) => FindAdjacentIndex(-1, isAnnotated) >= 0;
    public bool CanMoveNext(Func<int, bool> isAnnotated) => FindAdjacentIndex(1, isAnnotated) >= 0;

    public bool TrySetIndex(int target)
    {
        if (target < 0 || target >= Images.Length || target == CurrentIndex)
            return false;
        CurrentIndex = target;
        return true;
    }
}
