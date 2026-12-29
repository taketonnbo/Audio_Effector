using System.ComponentModel;
using System.Globalization;
using AudioEffector.McpServer.Resources;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AudioEffector.McpServer.Prompts;

/// <summary>
/// Audio Effector の代表的な AI 連携ユースケースを 1 クリック／コマンドで呼び出せる定型ワークフロープロンプト群です。
/// </summary>
[McpServerPromptType]
public sealed class AudioEffectorPrompts
{
    /// <summary>
    /// <c>create_mood_playlist</c> プロンプトの既定曲数。
    /// </summary>
    public const string DEFAULT_TRACK_COUNT = "15";

    private const int MIN_TRACK_COUNT = 1;
    private const int MAX_TRACK_COUNT = 200;

    /// <summary>
    /// 指定された気分・シーンに合う楽曲をライブラリから選定し、プレイリスト作成から再生までを案内するワークフロープロンプトを生成します。
    /// </summary>
    /// <param name="mood">プレイリストのテーマとなる気分・シーン（必須、例: <c>夜のドライブ</c>, <c>集中作業</c>）。</param>
    /// <param name="trackCount">目標収録曲数（任意、1〜200 の整数文字列、既定値: <c>15</c>）。</param>
    /// <returns>構造化ワークフロー指示を含むユーザープロンプトメッセージ。</returns>
    [McpServerPrompt(Name = "create_mood_playlist", Title = "気分に合うプレイリスト作成")]
    [Description("指定した気分・シーンに合う楽曲をライブラリから探し、プレイリストを作成・再生する定型ワークフロープロンプトを生成します。")]
    public PromptMessage CreateMoodPlaylist(
        [Description("プレイリストのテーマとなる気分・シーン（必須、例: \"夜のドライブ\", \"集中作業\", \"休日の朝\"）")] string mood,
        [Description("目標収録曲数（任意、1〜200 の整数文字列、既定値: \"15\"）")] string? trackCount = DEFAULT_TRACK_COUNT)
    {
        string normalizedMood = string.IsNullOrWhiteSpace(mood)
            ? "おまかせの気分"
            : mood.Trim();
        int resolvedTrackCount = ResolveTrackCount(trackCount);

        string promptText = $"""
            Audio Effector の楽曲ライブラリを使って、「{normalizedMood}」の気分・シーンに合うプレイリスト（目標 {resolvedTrackCount} 曲）を作成してください。

            以下の手順で進めてください：
            1. まず `{AudioEffectorResources.URI_LIBRARY_SUMMARY}` および `{AudioEffectorResources.URI_TAGS_CLOUD}`（または `list_tags`）を参照し、ライブラリ内の主要ジャンルや既存スマートタグを把握する。
            2. `search_tracks` や `list_tags`（必要に応じて `get_top_played_tracks`）を使い、「{normalizedMood}」に合う候補楽曲を幅広く探索する。
            3. アーティストの偏りや曲調の流れを考慮して {resolvedTrackCount} 曲前後（ライブラリ内の該当曲が少ない場合は見つかった範囲）を選定し、選曲理由と曲目リストを分かりやすく提示する。
            4. `create_playlist` ツールで選定した楽曲（`trackIds`）から適切なタイトルのプレイリストを作成・永続化する。
            5. 作成後、そのまま再生したいかユーザーに確認するか、再生指示がある場合は `{AudioEffectorResources.URI_PLAYBACK_NOW_PLAYING}` で起動状態を確認のうえ、未起動なら `launch_app`（例: `mode: "mini_player"`）を実行してから `play_playlist` で再生を開始する。
            """;

        return CreateUserMessage(promptText);
    }

    /// <summary>
    /// ユーザーのリスニング統計とライブラリ構成を分析し、傾向レポートとおすすめプレイリスト案を提示するワークフロープロンプトを生成します。
    /// </summary>
    /// <param name="focus">重点分析したい観点（任意、例: <c>隠れた名曲の発掘</c>, <c>ジャンル偏り分析</c>）。</param>
    /// <returns>構造化ワークフロー指示を含むユーザープロンプトメッセージ。</returns>
    [McpServerPrompt(Name = "analyze_listening_habits", Title = "リスニング傾向レポート作成")]
    [Description("ライブラリ概要やリスニング統計を参照して聴取傾向を分析し、レポートとおすすめプレイリスト案を提示するプロンプトを生成します。")]
    public PromptMessage AnalyzeListeningHabits(
        [Description("重点的に分析したい観点（任意、例: \"隠れた名曲の発掘\", \"ジャンル偏り分析\", \"直近30日の変化\"）")] string? focus = null)
    {
        string focusSection = string.IsNullOrWhiteSpace(focus)
            ? "全体的な聴取傾向（よく聴くジャンル・アーティスト、ピーク時間帯／曜日、音質構成、ライブラリ活用度）をバランスよく分析してください。"
            : $"特に「{focus.Trim()}」の観点を重視して深掘り分析してください。";

        string promptText = $"""
            Audio Effector のライブラリ情報とリスニング統計を分析し、パーソナライズされたリスニング傾向レポートを作成してください。

            分析方針：
            {focusSection}

            以下の手順で進めてください：
            1. `{AudioEffectorResources.URI_LIBRARY_SUMMARY}` と `{AudioEffectorResources.URI_PLAYLISTS_LIST}` を参照してライブラリ全体の規模・ジャンル構成・既存プレイリストを把握する。
            2. `get_library_stats`（全期間 `all` および直近 `30d`）、`get_top_played_tracks`、`get_listening_stats` を実行して再生回数・累計聴取時間・ピーク時間帯／曜日・トップアーティスト／楽曲を取得する。
            3. 再生データが十分にある場合は傾向のハイライトと意外な発見をまとめ、再生データが少ない・未記録の場合はライブラリ構成（ジャンル・ハイレゾ比率・お気に入り曲）をベースに分析する。
            4. 分析結果に基づき、次に楽しむのにおすすめなプレイリスト案（2〜3 案）を具体的な選曲方針とともに提案する（ユーザーが希望すればそのまま `create_playlist` で作成できる旨も案内する）。
            """;

        return CreateUserMessage(promptText);
    }

    /// <summary>
    /// 現在再生中の楽曲情報と好みの音質傾向に合わせて 10 バンドイコライザー設定を提案・適用するワークフロープロンプトを生成します。
    /// </summary>
    /// <param name="preference">希望する音質・リスニング環境（任意、例: <c>低音重視</c>, <c>ボーカル明瞭</c>, <c>深夜リスニング</c>）。</param>
    /// <returns>構造化ワークフロー指示を含むユーザープロンプトメッセージ。</returns>
    [McpServerPrompt(Name = "tune_equalizer_for_current_track", Title = "再生中トラック向けEQ調整")]
    [Description("現在再生中のトラック情報と好みに合わせて 10 バンドイコライザー設定を提案・適用する定型ワークフロープロンプトを生成します。")]
    public PromptMessage TuneEqualizerForCurrentTrack(
        [Description("希望する音質・リスニング環境（任意、例: \"低音重視\", \"ボーカル明瞭\", \"深夜リスニング\"）")] string? preference = null)
    {
        string preferenceSection = string.IsNullOrWhiteSpace(preference)
            ? "特段の指定がないため、再生中トラックのジャンル・楽器構成に自然に調和するバランス重視のチューニングを提案してください。"
            : $"ユーザーの好み・リスニング環境として「{preference.Trim()}」を優先反映したチューニングを提案してください。";

        string promptText = $"""
            Audio Effector で現在再生中の楽曲に合わせて、10 バンドイコライザー（31.25Hz〜16kHz）の最適な設定を提案・適用してください。

            チューニング方針：
            {preferenceSection}

            以下の手順で進めてください：
            1. まず `{AudioEffectorResources.URI_PLAYBACK_NOW_PLAYING}` を読み取り、Audio Effector 本体の起動状態と現在再生中トラック（タイトル・アーティスト・アルバム等）を確認する。
               - 本体が未起動（`appRunning: false`）または停止中（`track: null`）の場合は、その旨をユーザーへ伝え、必要なら `launch_app` や `play_track` で再生開始するか、任意のジャンル・曲名ベースのプリセット提案へ切り替える。
            2. 再生中トラックのジャンル等の追加メタデータが必要であれば `search_tracks` で詳細を確認し、`list_equalizer_presets` および起動中なら `get_equalizer_state` で現在のイコライザー設定と利用可能プリセットを把握する。
            3. 楽曲特性と希望傾向を踏まえ、既存プリセットの活用案または 10 バンドの具体的な推奨ゲイン値（-12.0〜+12.0 dB、必要に応じてプリアンプやソフトリミッター設定）を理由付きで提案する。
            4. 本体が起動中でユーザーが適用を望む（または即時適用を指示している）場合は、`apply_equalizer_preset` または `set_equalizer_bands` でリアルタイム適用し、気に入った設定は必要に応じて `save_equalizer_preset` でカスタムプリセット保存を提案する。
            """;

        return CreateUserMessage(promptText);
    }

    private static int ResolveTrackCount(string? rawTrackCount)
    {
        if (int.TryParse(rawTrackCount?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
            && parsed >= MIN_TRACK_COUNT
            && parsed <= MAX_TRACK_COUNT)
        {
            return parsed;
        }

        return int.Parse(DEFAULT_TRACK_COUNT, CultureInfo.InvariantCulture);
    }

    private static PromptMessage CreateUserMessage(string text)
    {
        return new PromptMessage
        {
            Role = Role.User,
            Content = new TextContentBlock
            {
                Text = text,
            },
        };
    }
}
