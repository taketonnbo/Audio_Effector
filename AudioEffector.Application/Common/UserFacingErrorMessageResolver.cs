using System;
using System.IO;
using System.Security;
using System.Text.Json;

namespace AudioEffector.Application.Common;

/// <summary>
/// アプリケーション全体で発生する代表的な .NET / OS 例外を、ユーザー向けの安全な日本語エラーメッセージへ変換する共通ヘルパークラスです
/// </summary>
public static class UserFacingErrorMessageResolver
{
    /// <summary>
    /// アクセス権限不足時の既定メッセージ
    /// </summary>
    public const string ACCESS_DENIED_MESSAGE =
        "ファイルまたはフォルダへのアクセス権限がありません。保存先のアクセス権限や、他アプリ・セキュリティソフトによるロックをご確認のうえ再試行してください。";

    /// <summary>
    /// ファイル・フォルダ・ドライブ未検出時の既定メッセージ
    /// </summary>
    public const string NOT_FOUND_MESSAGE =
        "指定されたファイル・フォルダ、またはドライブが見つかりませんでした。パスや接続状態をご確認のうえ再試行してください。";

    /// <summary>
    /// パス形式不正・文字数上限超過時の既定メッセージ
    /// </summary>
    public const string INVALID_PATH_MESSAGE =
        "指定されたパス形式が不正か、使用できない文字または文字数上限を超えています。別のフォルダやファイル名を指定してください。";

    /// <summary>
    /// ディスク空き容量不足時の既定メッセージ
    /// </summary>
    public const string DISK_FULL_MESSAGE =
        "保存先ドライブの空き容量が不足しているため処理を完了できませんでした。不要なファイルを削除して空き容量を確保してから再試行してください。";

    /// <summary>
    /// ファイルロック・共有違反時の既定メッセージ
    /// </summary>
    public const string SHARING_VIOLATION_MESSAGE =
        "対象ファイルが別のアプリケーションまたはプロセスで使用中のため処理を完了できませんでした。該当アプリを閉じてから再試行してください。";

    /// <summary>
    /// 一般的なファイル入出力失敗時の既定メッセージ
    /// </summary>
    public const string IO_ERROR_MESSAGE =
        "ファイルの読み書き中に入出力エラーが発生しました。ドライブの接続状態や空き容量をご確認のうえ再試行してください。";

    /// <summary>
    /// JSON 設定・データファイル破損時の既定メッセージ
    /// </summary>
    public const string JSON_FORMAT_ERROR_MESSAGE =
        "設定ファイルまたはデータファイルの形式が破損しているため読み込めませんでした。ファイルの状態やバックアップをご確認ください。";

    /// <summary>
    /// タイムアウト・ロック競合時の既定メッセージ
    /// </summary>
    public const string TIMEOUT_ERROR_MESSAGE =
        "処理またはファイルロックの待機がタイムアウトしました。他の処理が完了するのを待ってから再試行してください。";

    /// <summary>
    /// メモリ不足時の既定メッセージ
    /// </summary>
    public const string OUT_OF_MEMORY_MESSAGE =
        "メモリが不足しているため処理を完了できませんでした。他のアプリケーションを終了してから再試行してください。";

    /// <summary>
    /// 分類不能な予期しない例外時の既定メッセージ
    /// </summary>
    public const string DEFAULT_ERROR_MESSAGE =
        "予期しないエラーが発生しました。時間をおいて再試行するか、アプリケーションを再起動してログファイルをご確認ください。";

    /// <summary>
    /// 未処理例外ダイアログ本文の標準ヘッダー
    /// </summary>
    public const string UNHANDLED_EXCEPTION_HEADER = "予期しないエラーが発生しました。";

    /// <summary>
    /// 未処理例外ダイアログ本文の標準対処案内
    /// </summary>
    public const string UNHANDLED_EXCEPTION_GUIDANCE =
        "アプリケーションを再起動するか、詳細情報およびログファイルをご確認ください。";

    private const int HRESULT_ERROR_SHARING_VIOLATION = unchecked((int)0x80070020);
    private const int HRESULT_ERROR_LOCK_VIOLATION = unchecked((int)0x80070021);
    private const int HRESULT_ERROR_HANDLE_DISK_FULL = unchecked((int)0x80070027);
    private const int HRESULT_ERROR_DISK_FULL = unchecked((int)0x80070070);
    private const int MAX_SAFE_MESSAGE_LENGTH = 300;

    private static readonly string[] TechnicalOrSystemMessageIndicators =
    [
        "hresult",
        "0x80",
        "stacktrace",
        "exception",
        " at ",
        ":\\",
        "\\\\",
        "system.",
        "parameter '",
        "へのアクセスが拒否されました",
        "別のプロセスで使用されているため",
        "デバイスが準備できていません",
        "指定されたパスが見つかりません",
        "指定されたファイルが見つかりません",
        "ディスクに十分な空き領域がありません",
        "メディアは書き込み禁止",
        "ネットワーク パスが見つかりません",
        "ファイル '",
        "パス '",
        "ファイルまたはアセンブリ",
    ];

    /// <summary>
    /// 指定された <see cref="IOException"/> がディスク容量不足エラーかどうかを判定します
    /// </summary>
    /// <param name="exception">判定対象の I/O 例外</param>
    /// <returns>ディスク容量不足の場合は <see langword="true"/></returns>
    public static bool IsDiskFullException(IOException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception.HResult == HRESULT_ERROR_DISK_FULL
            || exception.HResult == HRESULT_ERROR_HANDLE_DISK_FULL;
    }

    /// <summary>
    /// 指定された <see cref="IOException"/> が他プロセスによる共有違反・ロック競合エラーかどうかを判定します
    /// </summary>
    /// <param name="exception">判定対象の I/O 例外</param>
    /// <returns>共有違反またはロック競合の場合は <see langword="true"/></returns>
    public static bool IsSharingViolationException(IOException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception.HResult == HRESULT_ERROR_SHARING_VIOLATION
            || exception.HResult == HRESULT_ERROR_LOCK_VIOLATION;
    }

    /// <summary>
    /// 指定された例外チェーン内に特定の例外型が含まれるかどうかを判定します
    /// </summary>
    /// <typeparam name="TException">検索する例外型</typeparam>
    /// <param name="exception">起点となる例外</param>
    /// <returns>該当する例外が含まれる場合は <see langword="true"/></returns>
    public static bool ContainsException<TException>(Exception exception)
        where TException : Exception
    {
        ArgumentNullException.ThrowIfNull(exception);
        return MatchesAnyInChain(exception, static current => current is TException);
    }

    /// <summary>
    /// 指定されたメッセージが英語生例外や技術的パス情報を含まない安全な日本語ユーザーメッセージかどうかを判定します
    /// </summary>
    /// <param name="message">判定対象のメッセージ文字列</param>
    /// <returns>UI へ安全に表示できる日本語メッセージの場合は <see langword="true"/></returns>
    public static bool IsSafeUserMessage(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return false;
        }

        string trimmed = message.Trim();
        if (trimmed.Length > MAX_SAFE_MESSAGE_LENGTH
            || trimmed.Contains('\n', StringComparison.Ordinal)
            || trimmed.Contains('\r', StringComparison.Ordinal))
        {
            return false;
        }

        if (!ContainsJapaneseCharacter(trimmed))
        {
            return false;
        }

        foreach (string indicator in TechnicalOrSystemMessageIndicators)
        {
            if (trimmed.Contains(indicator, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 既に文字列化されたエラーメッセージが UI へ安全に表示可能かを確認し、生英語や技術文字列であればフォールバックを返します
    /// </summary>
    /// <param name="message">検査対象のメッセージ</param>
    /// <param name="fallbackMessage">安全でない場合に返す既定メッセージ</param>
    /// <returns>安全なユーザー向け日本語メッセージ</returns>
    public static string EnsureSafeUserMessage(string? message, string fallbackMessage)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fallbackMessage);
        return IsSafeUserMessage(message) ? message!.Trim() : fallbackMessage;
    }

    /// <summary>
    /// 発生した例外をユーザー向けの安全な日本語エラーメッセージへ変換します
    /// </summary>
    /// <param name="exception">発生した例外</param>
    /// <param name="operationContext">失敗した操作の見出し（例: 「プレイリストの保存に失敗しました」）。省略可</param>
    /// <param name="fallbackMessage">分類不能な例外時に使用する既定メッセージ。省略時は <see cref="DEFAULT_ERROR_MESSAGE"/></param>
    /// <returns>原因と対処案内を含む日本語エラーメッセージ</returns>
    public static string ResolveErrorMessage(
        Exception exception,
        string? operationContext = null,
        string? fallbackMessage = null)
    {
        ArgumentNullException.ThrowIfNull(exception);

        string resolvedFallback = string.IsNullOrWhiteSpace(fallbackMessage)
            ? DEFAULT_ERROR_MESSAGE
            : fallbackMessage.Trim();

        string detail = ResolveExceptionDetail(exception, resolvedFallback);
        if (string.IsNullOrWhiteSpace(operationContext))
        {
            return detail;
        }

        string trimmedContext = operationContext.Trim();
        if (!trimmedContext.EndsWith('。'))
        {
            trimmedContext += "。";
        }

        return $"{trimmedContext}{detail}";
    }

    /// <summary>
    /// アプリケーション全体の未処理例外ダイアログ本文向けに、生の英語例外メッセージを露出させない日本語メッセージを構築します
    /// </summary>
    /// <param name="exception">発生した未処理例外</param>
    /// <returns>見出し・原因要約・対処案内を含む日本語メッセージ本文</returns>
    public static string ResolveUnhandledExceptionMessage(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        string detail = ResolveExceptionDetail(exception, fallbackMessage: string.Empty);
        if (string.IsNullOrWhiteSpace(detail))
        {
            return $"{UNHANDLED_EXCEPTION_HEADER}\n{UNHANDLED_EXCEPTION_GUIDANCE}";
        }

        return $"{UNHANDLED_EXCEPTION_HEADER}\n{detail}\n{UNHANDLED_EXCEPTION_GUIDANCE}";
    }

    private static string ResolveExceptionDetail(Exception exception, string fallbackMessage)
    {
        Exception target = UnwrapAggregate(exception);

        if (ContainsException<OutOfMemoryException>(target))
        {
            return OUT_OF_MEMORY_MESSAGE;
        }

        if (target is UnauthorizedAccessException or SecurityException
            || ContainsException<UnauthorizedAccessException>(target)
            || ContainsException<SecurityException>(target))
        {
            return ACCESS_DENIED_MESSAGE;
        }

        if (target is PathTooLongException || ContainsException<PathTooLongException>(target))
        {
            return INVALID_PATH_MESSAGE;
        }

        if (target is DirectoryNotFoundException or FileNotFoundException or DriveNotFoundException
            || ContainsException<DirectoryNotFoundException>(target)
            || ContainsException<FileNotFoundException>(target)
            || ContainsException<DriveNotFoundException>(target))
        {
            return NOT_FOUND_MESSAGE;
        }

        if (FindException<IOException>(target) is IOException ioEx)
        {
            if (IsDiskFullException(ioEx))
            {
                return DISK_FULL_MESSAGE;
            }

            if (IsSharingViolationException(ioEx))
            {
                return SHARING_VIOLATION_MESSAGE;
            }

            return IO_ERROR_MESSAGE;
        }

        if (target is JsonException || ContainsException<JsonException>(target))
        {
            return JSON_FORMAT_ERROR_MESSAGE;
        }

        if (target is TimeoutException || ContainsException<TimeoutException>(target))
        {
            return TIMEOUT_ERROR_MESSAGE;
        }

        if (target is (ArgumentException and not ArgumentNullException and not ArgumentOutOfRangeException)
            or NotSupportedException)
        {
            return INVALID_PATH_MESSAGE;
        }

        return fallbackMessage;
    }

    private static Exception UnwrapAggregate(Exception exception)
    {
        if (exception is AggregateException aggregate)
        {
            AggregateException flattened = aggregate.Flatten();
            if (flattened.InnerExceptions.Count == 1)
            {
                return flattened.InnerExceptions[0];
            }
        }

        return exception;
    }

    private static TException? FindException<TException>(Exception root)
        where TException : Exception
    {
        if (root is TException direct)
        {
            return direct;
        }

        if (root is AggregateException aggregate)
        {
            foreach (Exception inner in aggregate.InnerExceptions)
            {
                if (FindException<TException>(inner) is TException found)
                {
                    return found;
                }
            }
        }

        return root.InnerException is not null ? FindException<TException>(root.InnerException) : null;
    }

    private static bool ContainsJapaneseCharacter(string text)
    {
        foreach (char c in text)
        {
            if ((c >= '\u3040' && c <= '\u309F')
                || (c >= '\u30A0' && c <= '\u30FF')
                || (c >= '\u4E00' && c <= '\u9FFF'))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesAnyInChain(Exception root, Func<Exception, bool> predicate)
    {
        if (predicate(root))
        {
            return true;
        }

        if (root is AggregateException aggregate)
        {
            foreach (Exception inner in aggregate.InnerExceptions)
            {
                if (MatchesAnyInChain(inner, predicate))
                {
                    return true;
                }
            }
        }

        return root.InnerException is not null && MatchesAnyInChain(root.InnerException, predicate);
    }
}
