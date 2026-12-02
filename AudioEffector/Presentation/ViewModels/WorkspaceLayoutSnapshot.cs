namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// フォーカスモード（Zen Mode）開始前のワークスペースペイン状態を保持するスナップショット
/// </summary>
/// <param name="IsSidebarPinned">左サイドバーの固定展開状態</param>
/// <param name="IsRightPanelOpen">右側情報パネルの開閉状態</param>
/// <param name="IsAlbumViewMaximized">右側パネルのアルバム表示最大化状態</param>
/// <param name="ActiveRightExtensionPanel">右側下部拡張領域のアクティブパネル種別</param>
/// <param name="IsPlayQueuePanelOpen">再生キュースライドパネルの開閉状態</param>
/// <param name="IsSpectrumVisible">下部スペクトラムアナライザの表示状態</param>
/// <param name="IsBreadcrumbVisible">パンくずリストの表示状態</param>
/// <param name="IsStatusBarVisible">下部ステータスバーの表示状態</param>
public readonly record struct WorkspaceLayoutSnapshot(
    bool IsSidebarPinned,
    bool IsRightPanelOpen,
    bool IsAlbumViewMaximized,
    RightExtensionPanelType ActiveRightExtensionPanel,
    bool IsPlayQueuePanelOpen,
    bool IsSpectrumVisible,
    bool IsBreadcrumbVisible,
    bool IsStatusBarVisible = true);
