namespace AudioEffector.Domain.Enums;

/// <summary>
/// 多段照合によって確定した楽曲同一性のマッチ段階
/// </summary>
public enum TrackIdentityMatchStage
{
    /// <summary>
    /// Stage 1: 既存 FilePath の完全一致
    /// </summary>
    FilePath,

    /// <summary>
    /// Stage 2: AudioContentHash（音声コンテンツハッシュ）の一致
    /// </summary>
    ContentHash,

    /// <summary>
    /// Stage 3: 有効メタデータ（Title + Artist + Album + TrackNumber 互換 + Duration ±5秒以内）の一致
    /// </summary>
    Metadata,

    /// <summary>
    /// Stage 4: タグ未設定曲フォールバック（Title + Duration ±5秒以内、旧パスに別ファイル非現存）の一致
    /// </summary>
    UntaggedFallback,

    /// <summary>
    /// Stage 5: いずれにも一致せず新規 TrackId を割り当て
    /// </summary>
    NewlyAssigned,
}
