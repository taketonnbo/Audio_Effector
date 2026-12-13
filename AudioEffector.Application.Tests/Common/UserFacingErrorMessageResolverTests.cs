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
public sealed class UserFacingErrorMessageResolverTests
{
    private const int HRESULT_DISK_FULL = unchecked((int)0x80070070);
    private const int HRESULT_SHARING_VIOLATION = unchecked((int)0x80070020);

    [Fact]
    public void ResolveErrorMessage_UnauthorizedAccessException_権限不足の日本語メッセージを返し生英語を含まないこと()
    {
        var ex = new UnauthorizedAccessException("Access to the path 'C:\\secret\\playlists.json' is denied.");

        string result = UserFacingErrorMessageResolver.ResolveErrorMessage(ex, "プレイリストの保存に失敗しました");

        Assert.Contains("プレイリストの保存に失敗しました。", result);
        Assert.Contains(UserFacingErrorMessageResolver.ACCESS_DENIED_MESSAGE, result);
        Assert.DoesNotContain("Access to the path", result);
        Assert.DoesNotContain("C:\\secret", result);
    }

    [Fact]
    public void ResolveErrorMessage_SecurityException_権限不足の日本語メッセージを返すこと()
    {
        var ex = new SecurityException("Requested registry access is not allowed.");

        string result = UserFacingErrorMessageResolver.ResolveErrorMessage(ex);

        Assert.Equal(UserFacingErrorMessageResolver.ACCESS_DENIED_MESSAGE, result);
        Assert.DoesNotContain("registry", result);
    }

    [Theory]
    [InlineData(typeof(DirectoryNotFoundException), "Could not find a part of the path 'Z:\\missing'.")]
    [InlineData(typeof(FileNotFoundException), "Could not find file 'C:\\temp\\tracks.json'.")]
    [InlineData(typeof(DriveNotFoundException), "Could not find the drive 'Z:\\'.")]
    public void ResolveErrorMessage_NotFound系例外_存在確認案内の日本語メッセージを返すこと(Type exceptionType, string rawMessage)
    {
        var ex = (Exception)Activator.CreateInstance(exceptionType, rawMessage)!;

        string result = UserFacingErrorMessageResolver.ResolveErrorMessage(ex);

        Assert.Equal(UserFacingErrorMessageResolver.NOT_FOUND_MESSAGE, result);
        Assert.DoesNotContain("Could not find", result);
    }

    [Theory]
    [InlineData(typeof(PathTooLongException), "The specified path, file name, or both are too long.")]
    [InlineData(typeof(ArgumentException), "Illegal characters in path.")]
    [InlineData(typeof(NotSupportedException), "The given path's format is not supported.")]
    public void ResolveErrorMessage_パス不正系例外_パス形式確認案内の日本語メッセージを返すこと(Type exceptionType, string rawMessage)
    {
        var ex = (Exception)Activator.CreateInstance(exceptionType, rawMessage)!;

        string result = UserFacingErrorMessageResolver.ResolveErrorMessage(ex);

        Assert.Equal(UserFacingErrorMessageResolver.INVALID_PATH_MESSAGE, result);
        Assert.DoesNotContain(rawMessage, result);
    }

    [Fact]
    public void ResolveErrorMessage_IOExceptionディスク容量不足_空き容量不足の日本語メッセージを返すこと()
    {
        var ex = new IOException("There is not enough space on the disk.", HRESULT_DISK_FULL);

        string result = UserFacingErrorMessageResolver.ResolveErrorMessage(ex);

        Assert.True(UserFacingErrorMessageResolver.IsDiskFullException(ex));
        Assert.Equal(UserFacingErrorMessageResolver.DISK_FULL_MESSAGE, result);
        Assert.DoesNotContain("not enough space", result);
    }

    [Fact]
    public void ResolveErrorMessage_IOException共有違反_他アプリ使用中の日本語メッセージを返すこと()
    {
        var ex = new IOException("The process cannot access the file because it is being used by another process.", HRESULT_SHARING_VIOLATION);

        string result = UserFacingErrorMessageResolver.ResolveErrorMessage(ex);

        Assert.True(UserFacingErrorMessageResolver.IsSharingViolationException(ex));
        Assert.Equal(UserFacingErrorMessageResolver.SHARING_VIOLATION_MESSAGE, result);
        Assert.DoesNotContain("another process", result);
    }

    [Fact]
    public void ResolveErrorMessage_一般的なIOException_入出力エラーの日本語メッセージを返すこと()
    {
        var ex = new IOException("The device is not ready.");

        string result = UserFacingErrorMessageResolver.ResolveErrorMessage(ex);

        Assert.Equal(UserFacingErrorMessageResolver.IO_ERROR_MESSAGE, result);
        Assert.DoesNotContain("device is not ready", result);
    }

    [Fact]
    public void ResolveErrorMessage_JsonException_ファイル破損案内の日本語メッセージを返すこと()
    {
        var ex = new JsonException("Unexpected end when deserializing object.");

        string result = UserFacingErrorMessageResolver.ResolveErrorMessage(ex);

        Assert.Equal(UserFacingErrorMessageResolver.JSON_FORMAT_ERROR_MESSAGE, result);
        Assert.DoesNotContain("deserializing", result);
    }

    [Fact]
    public void ResolveErrorMessage_TimeoutException_ロック競合再試行案内の日本語メッセージを返すこと()
    {
        var ex = new TimeoutException("Timed out waiting for file lock.");

        string result = UserFacingErrorMessageResolver.ResolveErrorMessage(ex);

        Assert.Equal(UserFacingErrorMessageResolver.TIMEOUT_ERROR_MESSAGE, result);
        Assert.DoesNotContain("Timed out", result);
    }

    [Fact]
    public void ResolveErrorMessage_予期しない汎用例外_フォールバック日本語メッセージを返し生英語を含まないこと()
    {
        var ex = new InvalidOperationException("Internal engine state corrupted at 0x80004005");

        string result = UserFacingErrorMessageResolver.ResolveErrorMessage(ex);

        Assert.Equal(UserFacingErrorMessageResolver.DEFAULT_ERROR_MESSAGE, result);
        Assert.DoesNotContain("Internal engine", result);
        Assert.DoesNotContain("0x80004005", result);
    }

    [Fact]
    public void ResolveErrorMessage_AggregateExceptionラップ時_内部例外を分類して日本語メッセージを返すこと()
    {
        var ex = new AggregateException(new UnauthorizedAccessException("Access denied"));

        string result = UserFacingErrorMessageResolver.ResolveErrorMessage(ex);

        Assert.Equal(UserFacingErrorMessageResolver.ACCESS_DENIED_MESSAGE, result);
        Assert.DoesNotContain("Access denied", result);
    }

    [Fact]
    public void ResolveUnhandledExceptionMessage_生英語例外_本文に生英語を露出させず見出しと対処案内を返すこと()
    {
        var ex = new InvalidOperationException("Unhandled English exception message");

        string result = UserFacingErrorMessageResolver.ResolveUnhandledExceptionMessage(ex);

        Assert.Contains(UserFacingErrorMessageResolver.UNHANDLED_EXCEPTION_HEADER, result);
        Assert.Contains(UserFacingErrorMessageResolver.UNHANDLED_EXCEPTION_GUIDANCE, result);
        Assert.DoesNotContain("Unhandled English exception message", result);
    }

    [Theory]
    [InlineData("プレイリストの保存に失敗しました。", true)]
    [InlineData("Access to the path 'C:\\test' is denied.", false)]
    [InlineData("System.IO.IOException: failed", false)]
    [InlineData("パス 'C:\\secret' へのアクセスが拒否されました。", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsSafeUserMessage_安全判定が期待通り動作すること(string? candidate, bool expected)
    {
        Assert.Equal(expected, UserFacingErrorMessageResolver.IsSafeUserMessage(candidate));
    }

    [Fact]
    public void EnsureSafeUserMessage_生英語文字列の場合はフォールバックを返し安全な日本語はそのまま返すこと()
    {
        const string fallback = "処理に失敗しました。";

        Assert.Equal(
            "データ保存先の変更に失敗しました。",
            UserFacingErrorMessageResolver.EnsureSafeUserMessage("データ保存先の変更に失敗しました。", fallback));

        Assert.Equal(
            fallback,
            UserFacingErrorMessageResolver.EnsureSafeUserMessage("Raw English IOException message", fallback));
    }
}
