using System;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// コマンドパレットの候補リストに表示する単一項目モデル
/// </summary>
public sealed class CommandPaletteItem
{
    /// <summary>
    /// 項目の一意識別子
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// 候補の主表示タイトル
    /// </summary>
    public required string Title { get; init; }

    /// <summary>
    /// 候補の副表示テキスト（アーティスト・アルバム名・曲数・説明等）
    /// </summary>
    public string Subtitle { get; init; } = string.Empty;

    /// <summary>
    /// 種別ラベル（楽曲 / アルバム / アーティスト / プレイリスト / コマンド / タグ）
    /// </summary>
    public required string CategoryLabel { get; init; }

    /// <summary>
    /// 左端アイコンバッジ表示文字
    /// </summary>
    public required string BadgeText { get; init; }

    /// <summary>
    /// 右端ショートカットヒント文字列
    /// </summary>
    public string ShortcutHint { get; init; } = string.Empty;

    /// <summary>
    /// 候補項目の種別
    /// </summary>
    public required CommandPaletteItemKind Kind { get; init; }

    /// <summary>
    /// 候補項目に紐づくドメインオブジェクト等のペイロード
    /// </summary>
    public object? Payload { get; init; }

    /// <summary>
    /// 項目確定時に実行するアクション
    /// </summary>
    public Action? ExecuteAction { get; init; }

    /// <summary>
    /// 副表示テキストが存在するかどうか
    /// </summary>
    public bool HasSubtitle => !string.IsNullOrWhiteSpace(Subtitle);

    /// <summary>
    /// ショートカットヒントが存在するかどうか
    /// </summary>
    public bool HasShortcutHint => !string.IsNullOrWhiteSpace(ShortcutHint);
}

/// <summary>
/// コマンドパレットの検索モードを表す列挙体
/// </summary>
public enum CommandPaletteMode
{
    /// <summary>楽曲・アルバム・アーティスト・プレイリスト横断検索モード</summary>
    Search,

    /// <summary>アプリコマンド実行モード（&gt; プレフィックス）</summary>
    Command,

    /// <summary>スマートタグ・スマートミックス検索モード（# プレフィックス）</summary>
    Tag
}

/// <summary>
/// コマンドパレット候補項目の種別を表す列挙体
/// </summary>
public enum CommandPaletteItemKind
{
    /// <summary>楽曲</summary>
    Track,

    /// <summary>アルバム</summary>
    Album,

    /// <summary>アーティスト</summary>
    Artist,

    /// <summary>プレイリスト</summary>
    Playlist,

    /// <summary>アプリコマンド</summary>
    Command,

    /// <summary>スマートタグ</summary>
    Tag
}

/// <summary>
/// コマンドパレットに登録される実行可能コマンドの定義を表すクラス
/// </summary>
public sealed class CommandPaletteActionDescriptor
{
    /// <summary>
    /// 一意識別子
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// 表示タイトル
    /// </summary>
    public required string Title { get; init; }

    /// <summary>
    /// 補足説明（カテゴリや動作概要）
    /// </summary>
    public string Subtitle { get; init; } = string.Empty;

    /// <summary>
    /// ショートカットヒント表示文字列
    /// </summary>
    public string ShortcutHint { get; init; } = string.Empty;

    /// <summary>
    /// 検索一致用の追加キーワード群
    /// </summary>
    public string Keywords { get; init; } = string.Empty;

    /// <summary>
    /// コマンド実行デリゲート
    /// </summary>
    public required Action Execute { get; init; }

    /// <summary>
    /// コマンド実行可否判定デリゲート（未指定時は常に実行可能）
    /// </summary>
    public Func<bool>? CanExecute { get; init; }
}
