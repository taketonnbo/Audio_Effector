namespace AudioEffector.Domain.ReadModels;

/// <summary>
/// タグクラウド表示用のカスタムタグ集計情報を表す読み取り専用値レコード
/// </summary>
/// <param name="TagName">先頭 # を除いた正規化済みタグ名</param>
/// <param name="TrackCount">当該タグが付与されている楽曲数</param>
public sealed record TagSummary(string TagName, int TrackCount);
