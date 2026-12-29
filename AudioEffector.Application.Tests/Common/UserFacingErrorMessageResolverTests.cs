using System;
using System.IO;
using System.Security;
using System.Text.Json;
using AudioEffector.Application.Common;
using Xunit;

namespace AudioEffector.Application.Tests.Common;

/// <summary>
/// <see cref="UserFacingErrorMessageResolver"/> の例外分類・日本語メッセージ変換および安全判定を検証する単体テスト
/// </summary>
[Trait("Category", "Unit")]
public sealed class UserFacingErrorMessageResolverTests
{
    private const int HRESULT_DISK_FULL = unchecked((int)0x80070070);
    private const int HRESULT_SHARING_VIOLATION = unchecked((int)0x80070020);

    /// <summary>
    /// UnauthorizedAccessException が権限不足の日本語メッセージへ変換され、生英語やパスが露出しないことを検証します。
    /// </summary>
    [Fact]
    public void ResolveErrorMessage_UnauthorizedAccessException_権限不足の日本語メッセージを返し生英語を含まないこと()
    {
        // Arrange
        var ex = new UnauthorizedAccessException("Access to the path 'C:\\secret\\playlists.json' is denied.");

        // Act
        string result = UserFacingErrorMessageResolver.ResolveErrorMessage(ex, "プレイリストの保存に失敗しました");

        // Assert
        Assert.Contains("プレイリストの保存に失敗しました。", result);
        Assert.Contains(UserFacingErrorMessageResolver.ACCESS_DENIED_MESSAGE, result);
        Assert.DoesNotContain("Access to the path", result);
        Assert.DoesNotContain("C:\\secret", result);
    }

    /// <summary>
    /// SecurityException が権限不足の日本語メッセージへ変換されることを検証します。
    /// </summary>
    [Fact]
    public void ResolveErrorMessage_SecurityException_権限不足の日本語メッセージを返すこと()
    {
        // Arrange
        var ex = new SecurityException("Requested registry access is not allowed.");

        // Act
        string result = UserFacingErrorMessageResolver.ResolveErrorMessage(ex);

        // Assert
        Assert.Equal(UserFacingErrorMessageResolver.ACCESS_DENIED_MESSAGE, result);
        Assert.DoesNotContain("registry", result);
    }

    /// <summary>
    /// ファイル・フォルダ・ドライブ未検出系例外が存在確認案内の日本語メッセージへ変換されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(typeof(DirectoryNotFoundException), "Could not find a part of the path 'Z:\\missing'.")]
    [InlineData(typeof(FileNotFoundException), "Could not find file 'C:\\temp\\tracks.json'.")]
    [InlineData(typeof(DriveNotFoundException), "Could not find the drive 'Z:\\'.")]
    public void ResolveErrorMessage_NotFound系例外_存在確認案内の日本語メッセージを返すこと(Type exceptionType, string rawMessage)
    {
        // Arrange
        var ex = (Exception)Activator.CreateInstance(exceptionType, rawMessage)!;

        // Act
        string result = UserFacingErrorMessageResolver.ResolveErrorMessage(ex);

        // Assert
        Assert.Equal(UserFacingErrorMessageResolver.NOT_FOUND_MESSAGE, result);
        Assert.DoesNotContain("Could not find", result);
    }

    /// <summary>
    /// パス不正系例外がパス形式確認案内の日本語メッセージへ変換されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(typeof(PathTooLongException), "The specified path, file name, or both are too long.")]
    [InlineData(typeof(ArgumentException), "Illegal characters in path.")]
    [InlineData(typeof(NotSupportedException), "The given path's format is not supported.")]
    public void ResolveErrorMessage_パス不正系例外_パス形式確認案内の日本語メッセージを返すこと(Type exceptionType, string rawMessage)
    {
        // Arrange
        var ex = (Exception)Activator.CreateInstance(exceptionType, rawMessage)!;

        // Act
        string result = UserFacingErrorMessageResolver.ResolveErrorMessage(ex);

        // Assert
        Assert.Equal(UserFacingErrorMessageResolver.INVALID_PATH_MESSAGE, result);
        Assert.DoesNotContain(rawMessage, result);
    }

    /// <summary>
    /// ArgumentNullException および ArgumentOutOfRangeException がパス不正へ誤分類されずフォールバックされることを検証します。
    /// </summary>
    [Fact]
    public void ResolveErrorMessage_ArgumentNullおよびOutOfRange例外_パス不正に誤分類されずフォールバックされること()
    {
        // Arrange
        var nullEx = new ArgumentNullException("target", "Value cannot be null.");
        var rangeEx = new ArgumentOutOfRangeException("index", "Index was out of range.");

        // Act
        string nullResult = UserFacingErrorMessageResolver.ResolveErrorMessage(nullEx);
        string rangeResult = UserFacingErrorMessageResolver.ResolveErrorMessage(rangeEx);
        string unhandledNull = UserFacingErrorMessageResolver.ResolveUnhandledExceptionMessage(nullEx);

        // Assert
        Assert.Equal(UserFacingErrorMessageResolver.DEFAULT_ERROR_MESSAGE, nullResult);
        Assert.Equal(UserFacingErrorMessageResolver.DEFAULT_ERROR_MESSAGE, rangeResult);
        Assert.DoesNotContain(UserFacingErrorMessageResolver.INVALID_PATH_MESSAGE, unhandledNull);
        Assert.Contains(UserFacingErrorMessageResolver.UNHANDLED_EXCEPTION_HEADER, unhandledNull);
        Assert.Contains(UserFacingErrorMessageResolver.UNHANDLED_EXCEPTION_GUIDANCE, unhandledNull);
        Assert.DoesNotContain("Value cannot be null", unhandledNull);
    }

    /// <summary>
    /// OutOfMemoryException がメモリ不足案内の日本語メッセージへ変換されることを検証します。
    /// </summary>
    [Fact]
    public void ResolveErrorMessage_OutOfMemoryException_メモリ不足案内の日本語メッセージを返すこと()
    {
        // Arrange
        var ex = (Exception)Activator.CreateInstance(
            typeof(OutOfMemoryException),
            "Insufficient memory to continue the execution of the program.")!;

        // Act
        string result = UserFacingErrorMessageResolver.ResolveErrorMessage(ex);

        // Assert
        Assert.Equal(UserFacingErrorMessageResolver.OUT_OF_MEMORY_MESSAGE, result);
        Assert.DoesNotContain("Insufficient memory", result);
    }

    /// <summary>
    /// 複数の内部例外を持つ AggregateException でも内包例外を分類して日本語メッセージを返すことを検証します。
    /// </summary>
    [Fact]
    public void ResolveErrorMessage_複数内部例外を持つAggregateException_内包例外を分類して日本語メッセージを返すこと()
    {
        // Arrange
        var ex = new AggregateException(
            new InvalidOperationException("raw inner error"),
            new TimeoutException("Timed out waiting for lock."));

        // Act
        string result = UserFacingErrorMessageResolver.ResolveErrorMessage(ex);

        // Assert
        Assert.Equal(UserFacingErrorMessageResolver.TIMEOUT_ERROR_MESSAGE, result);
        Assert.DoesNotContain("Timed out", result);
        Assert.DoesNotContain("raw inner error", result);
    }

    /// <summary>
    /// OperationCanceledException がパス不正や I/O エラー等へ誤分類されずフォールバックされることを検証します。
    /// </summary>
    [Fact]
    public void ResolveErrorMessage_OperationCanceledException_既定フォールバックへ変換され生英語を露出しないこと()
    {
        // Arrange
        var ex = new OperationCanceledException("The operation was canceled.");

        // Act
        string result = UserFacingErrorMessageResolver.ResolveErrorMessage(ex);

        // Assert
        Assert.Equal(UserFacingErrorMessageResolver.DEFAULT_ERROR_MESSAGE, result);
        Assert.DoesNotContain("The operation was canceled", result);
    }

    /// <summary>
    /// ディスク容量不足の HResult を持つ IOException が空き容量不足メッセージへ変換されることを検証します。
    /// </summary>
    [Fact]
    public void ResolveErrorMessage_IOExceptionディスク容量不足_空き容量不足の日本語メッセージを返すこと()
    {
        // Arrange
        var ex = new IOException("There is not enough space on the disk.", HRESULT_DISK_FULL);

        // Act
        string result = UserFacingErrorMessageResolver.ResolveErrorMessage(ex);

        // Assert
        Assert.True(UserFacingErrorMessageResolver.IsDiskFullException(ex));
        Assert.Equal(UserFacingErrorMessageResolver.DISK_FULL_MESSAGE, result);
        Assert.DoesNotContain("not enough space", result);
    }

    /// <summary>
    /// 共有違反の HResult を持つ IOException が他アプリ使用中メッセージへ変換されることを検証します。
    /// </summary>
    [Fact]
    public void ResolveErrorMessage_IOException共有違反_他アプリ使用中の日本語メッセージを返すこと()
    {
        // Arrange
        var ex = new IOException("The process cannot access the file because it is being used by another process.", HRESULT_SHARING_VIOLATION);

        // Act
        string result = UserFacingErrorMessageResolver.ResolveErrorMessage(ex);

        // Assert
        Assert.True(UserFacingErrorMessageResolver.IsSharingViolationException(ex));
        Assert.Equal(UserFacingErrorMessageResolver.SHARING_VIOLATION_MESSAGE, result);
        Assert.DoesNotContain("another process", result);
    }

    /// <summary>
    /// 一般的な IOException が入出力エラーの日本語メッセージへ変換されることを検証します。
    /// </summary>
    [Fact]
    public void ResolveErrorMessage_一般的なIOException_入出力エラーの日本語メッセージを返すこと()
    {
        // Arrange
        var ex = new IOException("The device is not ready.");

        // Act
        string result = UserFacingErrorMessageResolver.ResolveErrorMessage(ex);

        // Assert
        Assert.Equal(UserFacingErrorMessageResolver.IO_ERROR_MESSAGE, result);
        Assert.DoesNotContain("device is not ready", result);
    }

    /// <summary>
    /// JsonException がファイル破損案内の日本語メッセージへ変換されることを検証します。
    /// </summary>
    [Fact]
    public void ResolveErrorMessage_JsonException_ファイル破損案内の日本語メッセージを返すこと()
    {
        // Arrange
        var ex = new JsonException("Unexpected end when deserializing object.");

        // Act
        string result = UserFacingErrorMessageResolver.ResolveErrorMessage(ex);

        // Assert
        Assert.Equal(UserFacingErrorMessageResolver.JSON_FORMAT_ERROR_MESSAGE, result);
        Assert.DoesNotContain("deserializing", result);
    }

    /// <summary>
    /// TimeoutException がロック競合・再試行案内の日本語メッセージへ変換されることを検証します。
    /// </summary>
    [Fact]
    public void ResolveErrorMessage_TimeoutException_ロック競合再試行案内の日本語メッセージを返すこと()
    {
        // Arrange
        var ex = new TimeoutException("Timed out waiting for file lock.");

        // Act
        string result = UserFacingErrorMessageResolver.ResolveErrorMessage(ex);

        // Assert
        Assert.Equal(UserFacingErrorMessageResolver.TIMEOUT_ERROR_MESSAGE, result);
        Assert.DoesNotContain("Timed out", result);
    }

    /// <summary>
    /// 分類外の汎用例外がフォールバック日本語メッセージへ変換され、生英語を含まないことを検証します。
    /// </summary>
    [Fact]
    public void ResolveErrorMessage_予期しない汎用例外_フォールバック日本語メッセージを返し生英語を含まないこと()
    {
        // Arrange
        var ex = new InvalidOperationException("Internal engine state corrupted at 0x80004005");

        // Act
        string result = UserFacingErrorMessageResolver.ResolveErrorMessage(ex);

        // Assert
        Assert.Equal(UserFacingErrorMessageResolver.DEFAULT_ERROR_MESSAGE, result);
        Assert.DoesNotContain("Internal engine", result);
        Assert.DoesNotContain("0x80004005", result);
    }

    /// <summary>
    /// 単一の内部例外をラップした AggregateException が内部例外の種類に応じて分類されることを検証します。
    /// </summary>
    [Fact]
    public void ResolveErrorMessage_AggregateExceptionラップ時_内部例外を分類して日本語メッセージを返すこと()
    {
        // Arrange
        var ex = new AggregateException(new UnauthorizedAccessException("Access denied"));

        // Act
        string result = UserFacingErrorMessageResolver.ResolveErrorMessage(ex);

        // Assert
        Assert.Equal(UserFacingErrorMessageResolver.ACCESS_DENIED_MESSAGE, result);
        Assert.DoesNotContain("Access denied", result);
    }

    /// <summary>
    /// 未処理例外メッセージ構築時に生の英語例外文字列が本文へ露出しないことを検証します。
    /// </summary>
    [Fact]
    public void ResolveUnhandledExceptionMessage_生英語例外_本文に生英語を露出させず見出しと対処案内を返すこと()
    {
        // Arrange
        var ex = new InvalidOperationException("Unhandled English exception message");

        // Act
        string result = UserFacingErrorMessageResolver.ResolveUnhandledExceptionMessage(ex);

        // Assert
        Assert.Contains(UserFacingErrorMessageResolver.UNHANDLED_EXCEPTION_HEADER, result);
        Assert.Contains(UserFacingErrorMessageResolver.UNHANDLED_EXCEPTION_GUIDANCE, result);
        Assert.DoesNotContain("Unhandled English exception message", result);
    }

    /// <summary>
    /// IsSafeUserMessage が安全な日本語メッセージと技術的・英語文字列を正しく判別することを検証します。
    /// </summary>
    [Theory]
    [InlineData("プレイリストの保存に失敗しました。", true)]
    [InlineData("Access to the path 'C:\\test' is denied.", false)]
    [InlineData("System.IO.IOException: failed", false)]
    [InlineData("パス 'C:\\secret' へのアクセスが拒否されました。", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsSafeUserMessage_安全判定が期待通り動作すること(string? candidate, bool expected)
    {
        // Act
        bool actual = UserFacingErrorMessageResolver.IsSafeUserMessage(candidate);

        // Assert
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// EnsureSafeUserMessage が安全な日本語をそのまま返し、生英語文字列をフォールバックへ置換することを検証します。
    /// </summary>
    [Fact]
    public void EnsureSafeUserMessage_生英語文字列の場合はフォールバックを返し安全な日本語はそのまま返すこと()
    {
        // Arrange
        const string fallback = "処理に失敗しました。";

        // Act
        string safe = UserFacingErrorMessageResolver.EnsureSafeUserMessage("データ保存先の変更に失敗しました。", fallback);
        string unsafeResult = UserFacingErrorMessageResolver.EnsureSafeUserMessage("Raw English IOException message", fallback);

        // Assert
        Assert.Equal("データ保存先の変更に失敗しました。", safe);
        Assert.Equal(fallback, unsafeResult);
    }
}
