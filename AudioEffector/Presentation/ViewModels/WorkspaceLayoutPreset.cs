namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// ワークスペースのレイアウトプリセット種別を表す列挙体
/// </summary>
public enum WorkspaceLayoutPreset
{
    /// <summary>
    /// 規定の初期レイアウトへリセットします
    /// </summary>
    Default,

    /// <summary>
    /// 音楽鑑賞に集中するレイアウト（左サイドバー格納・右側最大化パネル開・スペクトラム開・再生キュー閉）
    /// </summary>
    Listening,

    /// <summary>
    /// 歌詞・タグ編集向けのレイアウト（左サイドバー固定・右側コンパクト＋拡張タブ開・スペクトラム閉）
    /// </summary>
    Editing
}
