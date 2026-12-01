using Tandem.Core;
using Tandem.Core.Session;

namespace Tandem.Services;

/// <summary>The app-wide per-folder view memory (view mode and sort order).</summary>
public static class FolderViews
{
    public static FolderViewStore Store { get; } = new(AppPaths.FolderViewsFile);

    public static FolderView For(string folder) => Store.Get(folder) ?? FolderView.Default;
}
