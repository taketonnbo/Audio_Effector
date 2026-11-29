namespace AudioEffector.Domain.Entities;

/// <summary>
/// タグクラウド表示用のカスタムタグ集計情報を表す値レコード
/// </summary>
/// <param name="TagName">先頭 # を除いた正規化済みタグ名</param>
/// <param name="TrackCount">当該タグが付与されている楽曲数</param>
public sealed record TagSummary(string TagName, int TrackCount)
{
    /// <summary>
    /// 表示用の先頭 # 付きタグ名を取得します
    /// </summary>
    public string DisplayName => $"#{TagName}";
}
