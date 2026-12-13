using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;

namespace AudioEffector.Application.Common;

/// <summary>
/// 機器管理・転送（MTP / USB マスストレージ / 音声変換）で発生する例外を、ユーザー向けの安全な日本語エラーメッセージへ変換するヘルパークラスです
/// </summary>
public static class DeviceTransferErrorMessageResolver
{
    /// <summary>
    /// MTP 機器との通信切断・応答不能時の既定メッセージ
    /// </summary>
    public const string MTP_DISCONNECTED_MESSAGE =
        "接続機器との通信が切断されました。USB ケーブルの接続と端末の画面ロック解除（ファイル転送モード）をご確認のうえ再試行してください。";

    /// <summary>
    /// ドライブ消失・取り外し・フォルダアクセス不能時の既定メッセージ
    /// </summary>
    public const string DEVICE_NOT_FOUND_MESSAGE =
        "接続ドライブまたは転送先フォルダにアクセスできません。機器の接続状態をご確認のうえ再試行してください。";

    /// <summary>
    /// 機器または保存先の空き容量不足時の既定メッセージ
    /// </summary>
    public const string DISK_FULL_MESSAGE =
        "機器または保存先の空き容量が不足しています。不要なファイルを削除して空き容量を確保してから再試行してください。";

    /// <summary>
    /// 権限不足・書き込み保護・ファイル使用中時の既定メッセージ
    /// </summary>
    public const string ACCESS_DENIED_MESSAGE =
        "ファイルへのアクセスが拒否されました。機器の書き込み保護やアクセス権限、他アプリでの使用状況をご確認のうえ再試行してください。";

    /// <summary>
    /// 音声フォーマット変換（FFmpeg 等）失敗時の既定メッセージ
    /// </summary>
    public const string TRANSCODE_FAILED_MESSAGE =
        "音声形式の変換に失敗しました。元ファイルの状態または変換設定をご確認のうえ再試行してください。";

    /// <summary>
    /// 一般的な機器ファイル送受信 I/O 失敗時の既定メッセージ
    /// </summary>
    public const string IO_ERROR_MESSAGE =
        "機器とのファイル送受信中に入出力エラーが発生しました。USB 接続や空き容量をご確認のうえ再試行してください。";

    /// <summary>
    /// 分類不能な機器操作エラー時の既定メッセージ
    /// </summary>
    public const string DEFAULT_DEVICE_ERROR_MESSAGE =
        "機器の操作中に予期しないエラーが発生しました。機器の接続状態をご確認のうえ、時間をおいて再試行するかログファイルをご確認ください。";

    private const int HRESULT_FACILITY_MASK = unchecked((int)0xFFFF0000);
    private const int HRESULT_FACILITY_WIN32 = unchecked((int)0x80070000);
    private const int HRESULT_FACILITY_MEDIA_FOUNDATION = unchecked((int)0xC00D0000);
    private const int HRESULT_ERROR_NOT_READY = unchecked((int)0x80070015);
    private const int HRESULT_ERROR_GEN_FAILURE = unchecked((int)0x8007001F);
    private const int HRESULT_ERROR_BAD_NET_NAME = unchecked((int)0x80070043);
    private const int HRESULT_ERROR_DEVICE_NOT_CONNECTED = unchecked((int)0x8007048F);

    private static readonly string[] TranscodeIndicators =
    [
        "ffmpeg",
        "transcode",
        "decode",
        "encode",
        "音声変換",
        "デコード",
        "エンコード",
    ];

    /// <summary>
    /// 指定された例外が MTP 通信切断またはデバイス切断系の例外かどうかを判定します
    /// </summary>
    /// <param name="exception">判定対象の例外</param>
    /// <returns>MTP / デバイス切断系の例外の場合は <see langword="true"/></returns>
    public static bool IsDeviceDisconnectionException(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        if (FindException<COMException>(exception) is COMException comEx && !IsMediaFoundationHResult(comEx.HResult))
        {
            return true;
        }

        if (FindException<IOException>(exception) is IOException ioEx && IsDisconnectionWin32HResult(ioEx.HResult))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// 機器管理・転送処理で発生した例外をユーザー向けの安全な日本語エラーメッセージへ変換します
    /// </summary>
    /// <param name="exception">発生した例外</param>
    /// <param name="operationContext">失敗した操作の見出し（例: 「デバイスへの接続に失敗しました」）。省略可</param>
    /// <param name="isMtpDevice">対象機器が MTP デバイスかどうか</param>
    /// <returns>原因と対処案内を含む日本語エラーメッセージ</returns>
    public static string ResolveErrorMessage(
        Exception exception,
        string? operationContext = null,
        bool isMtpDevice = false)
    {
        ArgumentNullException.ThrowIfNull(exception);

        string detail = ResolveDeviceExceptionDetail(exception, isMtpDevice);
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
    /// 転送または逆取り込みが致命的エラー（MTP 切断・ドライブ消失等）で中断された際の日本語メッセージを構築します
    /// </summary>
    /// <param name="exception">中断原因となった例外</param>
    /// <param name="isMtpDevice">対象機器が MTP デバイスかどうか</param>
    /// <param name="isImport">逆取り込み（機器 → PC）の場合は <see langword="true"/>、通常転送（PC → 機器）の場合は <see langword="false"/></param>
    /// <returns>生例外文字列を含まない日本語中断メッセージ</returns>
    public static string ResolveFatalAbortMessage(
        Exception exception,
        bool isMtpDevice,
        bool isImport = false)
    {
        ArgumentNullException.ThrowIfNull(exception);

        bool isMtpComDisconnect = FindException<COMException>(exception) is COMException comEx
            && !IsMediaFoundationHResult(comEx.HResult);

        if (isMtpDevice || isMtpComDisconnect)
        {
            string header = isImport
                ? "MTP デバイスとの通信が切断されたため取り込みを中断しました。"
                : "MTP デバイスとの通信が切断されたため転送を中断しました。";
            return $"{header}USB ケーブルの接続と端末の画面ロック解除（ファイル転送モード）をご確認のうえ再試行してください。";
        }

        string fsHeader = isImport
            ? "保存先フォルダまたは接続ドライブにアクセスできなくなったため取り込みを中断しました。"
            : "転送先ドライブまたはフォルダにアクセスできなくなったため転送を中断しました。";
        return $"{fsHeader}機器の接続状態をご確認のうえ再試行してください。";
    }

    private static string ResolveDeviceExceptionDetail(Exception exception, bool isMtpDevice)
    {
        Exception target = UnwrapAggregate(exception);

        if (UserFacingErrorMessageResolver.ContainsException<OutOfMemoryException>(target))
        {
            return UserFacingErrorMessageResolver.OUT_OF_MEMORY_MESSAGE;
        }

        if (FindException<COMException>(target) is COMException comEx)
        {
            return IsMediaFoundationHResult(comEx.HResult)
                ? TRANSCODE_FAILED_MESSAGE
                : MTP_DISCONNECTED_MESSAGE;
        }

        if (target is UnauthorizedAccessException or SecurityException
            || UserFacingErrorMessageResolver.ContainsException<UnauthorizedAccessException>(target)
            || UserFacingErrorMessageResolver.ContainsException<SecurityException>(target))
        {
            return ACCESS_DENIED_MESSAGE;
        }

        if (target is DriveNotFoundException or DirectoryNotFoundException
            || UserFacingErrorMessageResolver.ContainsException<DriveNotFoundException>(target)
            || UserFacingErrorMessageResolver.ContainsException<DirectoryNotFoundException>(target))
        {
            return DEVICE_NOT_FOUND_MESSAGE;
        }

        if (target is FileNotFoundException || UserFacingErrorMessageResolver.ContainsException<FileNotFoundException>(target))
        {
            return UserFacingErrorMessageResolver.NOT_FOUND_MESSAGE;
        }

        if (target is PathTooLongException || UserFacingErrorMessageResolver.ContainsException<PathTooLongException>(target))
        {
            return UserFacingErrorMessageResolver.INVALID_PATH_MESSAGE;
        }

        if (FindException<IOException>(target) is IOException ioEx)
        {
            if (UserFacingErrorMessageResolver.IsDiskFullException(ioEx))
            {
                return DISK_FULL_MESSAGE;
            }

            if (UserFacingErrorMessageResolver.IsSharingViolationException(ioEx))
            {
                return ACCESS_DENIED_MESSAGE;
            }

            if (IsDisconnectionWin32HResult(ioEx.HResult))
            {
                return isMtpDevice ? MTP_DISCONNECTED_MESSAGE : DEVICE_NOT_FOUND_MESSAGE;
            }

            if (!IsWin32HResult(ioEx) && UserFacingErrorMessageResolver.IsSafeUserMessage(ioEx.Message))
            {
                return ioEx.Message.Trim();
            }

            return IO_ERROR_MESSAGE;
        }

        if (FindException<InvalidDataException>(target) is InvalidDataException invalidDataEx)
        {
            return UserFacingErrorMessageResolver.IsSafeUserMessage(invalidDataEx.Message)
                ? invalidDataEx.Message.Trim()
                : TRANSCODE_FAILED_MESSAGE;
        }

        if (FindException<FormatException>(target) is FormatException formatEx)
        {
            return UserFacingErrorMessageResolver.IsSafeUserMessage(formatEx.Message)
                ? formatEx.Message.Trim()
                : TRANSCODE_FAILED_MESSAGE;
        }

        if (target is TimeoutException || UserFacingErrorMessageResolver.ContainsException<TimeoutException>(target))
        {
            return UserFacingErrorMessageResolver.TIMEOUT_ERROR_MESSAGE;
        }

        if (target is (ArgumentException and not ArgumentNullException and not ArgumentOutOfRangeException)
            or NotSupportedException)
        {
            return UserFacingErrorMessageResolver.INVALID_PATH_MESSAGE;
        }

        if (IsTranscodeIndicatorPresent(target))
        {
            return TRANSCODE_FAILED_MESSAGE;
        }

        return DEFAULT_DEVICE_ERROR_MESSAGE;
    }

    private static bool IsDisconnectionWin32HResult(int hResult)
    {
        return hResult == HRESULT_ERROR_NOT_READY
            || hResult == HRESULT_ERROR_GEN_FAILURE
            || hResult == HRESULT_ERROR_BAD_NET_NAME
            || hResult == HRESULT_ERROR_DEVICE_NOT_CONNECTED;
    }

    private static bool IsWin32HResult(Exception exception)
    {
        return (exception.HResult & HRESULT_FACILITY_MASK) == HRESULT_FACILITY_WIN32;
    }

    private static bool IsMediaFoundationHResult(int hResult)
    {
        return (hResult & HRESULT_FACILITY_MASK) == HRESULT_FACILITY_MEDIA_FOUNDATION;
    }

    private static bool IsTranscodeIndicatorPresent(Exception exception)
    {
        Exception? current = exception;
        while (current is not null)
        {
            if (!string.IsNullOrWhiteSpace(current.Message))
            {
                foreach (string indicator in TranscodeIndicators)
                {
                    if (current.Message.Contains(indicator, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }

            current = current.InnerException;
        }

        return false;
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
}
