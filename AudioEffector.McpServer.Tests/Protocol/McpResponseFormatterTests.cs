using System.IO;
using System.Text.Json;
using AudioEffector.Application.Common;
using AudioEffector.McpServer.Configuration;
using AudioEffector.McpServer.Protocol;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using Moq;
using AppResult = AudioEffector.Application.Common.Result;

namespace AudioEffector.McpServer.Tests.Protocol;

[Trait("Category", "Unit")]
public sealed class McpResponseFormatterTests
{
    private sealed record SamplePayload(
        string TrackTitle,
        string? OptionalNote,
        McpTransportMode TransportMode);

    /// <summary>
    /// Success および SerializeSuccess が camelCase・null 省略・日本語非エスケープ・enum 文字列化で統一エンベロープを生成することを検証します。
    /// </summary>
    [Fact]
    public void Success_正常データ指定時_統一JSONエンベロープと規約どおりの形式で返却する()
    {
        // Arrange
        var payload = new SamplePayload("夜に駆ける", null, McpTransportMode.Stdio);

        // Act
        CallToolResult sut = McpResponseFormatter.Success(payload);
        string text = GetSingleText(sut);

        // Assert
        Assert.False(sut.IsError ?? false);
        Assert.Contains("夜に駆ける", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\\u", text, StringComparison.Ordinal);

        using JsonDocument doc = JsonDocument.Parse(text);
        JsonElement root = doc.RootElement;
        Assert.True(root.GetProperty("ok").GetBoolean());
        JsonElement data = root.GetProperty("data");
        Assert.Equal("夜に駆ける", data.GetProperty("trackTitle").GetString());
        Assert.False(data.TryGetProperty("optionalNote", out _));
        Assert.Equal("stdio", data.GetProperty("transportMode").GetString());
    }

    /// <summary>
    /// Error が details 未指定時に details キーを省略し、指定時にそのまま出力することを検証します。
    /// </summary>
    [Fact]
    public void Error_details有無指定時_構造化エラーJSONを正しく生成する()
    {
        // Arrange
        var details = new { parameter = "limit", min = 1, max = 200 };

        // Act
        CallToolResult withoutDetails = McpResponseFormatter.Error(McpErrorCodes.NOT_FOUND, "対象が見つかりません。");
        CallToolResult withDetails = McpResponseFormatter.Error(McpErrorCodes.INVALID_PARAMETER, "limit が範囲外です。", details);

        // Assert
        Assert.True(withoutDetails.IsError);
        using (JsonDocument doc = JsonDocument.Parse(GetSingleText(withoutDetails)))
        {
            Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
            JsonElement err = doc.RootElement.GetProperty("error");
            Assert.Equal(McpErrorCodes.NOT_FOUND, err.GetProperty("code").GetString());
            Assert.Equal("対象が見つかりません。", err.GetProperty("message").GetString());
            Assert.False(err.TryGetProperty("details", out _));
        }

        Assert.True(withDetails.IsError);
        using (JsonDocument doc = JsonDocument.Parse(GetSingleText(withDetails)))
        {
            JsonElement err = doc.RootElement.GetProperty("error");
            Assert.Equal(McpErrorCodes.INVALID_PARAMETER, err.GetProperty("code").GetString());
            JsonElement det = err.GetProperty("details");
            Assert.Equal("limit", det.GetProperty("parameter").GetString());
            Assert.Equal(1, det.GetProperty("min").GetInt32());
            Assert.Equal(200, det.GetProperty("max").GetInt32());
        }
    }

    /// <summary>
    /// FromResult（非ジェネリック）が成功時に正常応答、失敗時に元の診断文（ファイルパス含む）を露出せず公開用既定文とエラーログへ分離することを検証します。
    /// </summary>
    [Fact]
    public void FromResult_成功と失敗のResult指定時_内部診断文を露出せず公開用エラー応答へ変換する()
    {
        // Arrange
        var loggerMock = new Mock<ILogger>();
        loggerMock.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        AppResult successResult = AppResult.Success();
        AppResult failureResult = AppResult.Failure(@"プレイリストの読み込みに失敗: C:\SecretUsers\private\playlists.json");

        // Act
        CallToolResult okResponse = McpResponseFormatter.FromResult(successResult);
        CallToolResult errResponse = McpResponseFormatter.FromResult(
            failureResult,
            errorCode: McpErrorCodes.NOT_FOUND,
            logger: loggerMock.Object);
        string errText = GetSingleText(errResponse);

        // Assert
        Assert.False(okResponse.IsError ?? false);
        using (JsonDocument doc = JsonDocument.Parse(GetSingleText(okResponse)))
        {
            Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
            Assert.Equal("ok", doc.RootElement.GetProperty("data").GetProperty("status").GetString());
        }

        Assert.True(errResponse.IsError);
        Assert.DoesNotContain("SecretUsers", errText, StringComparison.Ordinal);
        Assert.DoesNotContain("playlists.json", errText, StringComparison.Ordinal);
        using (JsonDocument doc = JsonDocument.Parse(errText))
        {
            Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
            JsonElement err = doc.RootElement.GetProperty("error");
            Assert.Equal(McpErrorCodes.NOT_FOUND, err.GetProperty("code").GetString());
            Assert.Equal(McpErrorMapper.GetPublicMessage(McpErrorCodes.NOT_FOUND), err.GetProperty("message").GetString());
        }

        loggerMock.Verify(
            l => l.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((v, _) => v.ToString()!.Contains("playlists.json", StringComparison.Ordinal)),
                null,
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    /// <summary>
    /// FromResult（ジェネリック）が成功時に Value を data として返し、失敗時に内部パスを露出せず公開用既定文とログ記録へ分離することを検証します。
    /// </summary>
    [Fact]
    public void FromResultGeneric_成功と失敗のResultT指定時_内部診断文を露出せず期待される応答へ変換する()
    {
        // Arrange
        var loggerMock = new Mock<ILogger>();
        loggerMock.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        Result<SamplePayload> successResult = AppResult.Success(new SamplePayload("テスト曲", "メモ", McpTransportMode.Http));
        Result<SamplePayload> failureResult = AppResult.Failure<SamplePayload>(@"読み込みに失敗: C:\SecretUsers\private\tracks.json");

        // Act
        CallToolResult okResponse = McpResponseFormatter.FromResult(successResult);
        CallToolResult errResponse = McpResponseFormatter.FromResult(failureResult, logger: loggerMock.Object);
        string errText = GetSingleText(errResponse);

        // Assert
        Assert.False(okResponse.IsError ?? false);
        using (JsonDocument doc = JsonDocument.Parse(GetSingleText(okResponse)))
        {
            Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
            JsonElement data = doc.RootElement.GetProperty("data");
            Assert.Equal("テスト曲", data.GetProperty("trackTitle").GetString());
            Assert.Equal("メモ", data.GetProperty("optionalNote").GetString());
            Assert.Equal("http", data.GetProperty("transportMode").GetString());
        }

        Assert.True(errResponse.IsError);
        Assert.DoesNotContain("SecretUsers", errText, StringComparison.Ordinal);
        Assert.DoesNotContain("tracks.json", errText, StringComparison.Ordinal);
        using (JsonDocument doc = JsonDocument.Parse(errText))
        {
            JsonElement err = doc.RootElement.GetProperty("error");
            Assert.Equal(McpErrorCodes.INTERNAL_ERROR, err.GetProperty("code").GetString());
            Assert.Equal(McpErrorMapper.GetPublicMessage(McpErrorCodes.INTERNAL_ERROR), err.GetProperty("message").GetString());
        }

        loggerMock.Verify(
            l => l.Log(
                LogLevel.Error,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((v, _) => v.ToString()!.Contains("tracks.json", StringComparison.Ordinal)),
                null,
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    /// <summary>
    /// FromException がファイルパスを含む ArgumentException を INVALID_PARAMETER へ変換し、元の診断文を露出せずログへ記録することを検証します。
    /// </summary>
    [Fact]
    public void FromException_パスを含むArgumentException発生時_INVALID_PARAMETERと公開用既定文を返しパスを露出しない()
    {
        // Arrange
        var loggerMock = new Mock<ILogger>();
        loggerMock.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        var ex = new ArgumentException(@"不正なパス指定: C:\SecretUsers\private\track.flac", "filePath");

        // Act
        CallToolResult sut = McpResponseFormatter.FromException(ex, loggerMock.Object);
        string text = GetSingleText(sut);

        // Assert
        Assert.True(sut.IsError);
        Assert.DoesNotContain("SecretUsers", text, StringComparison.Ordinal);
        Assert.DoesNotContain("track.flac", text, StringComparison.Ordinal);

        using JsonDocument doc = JsonDocument.Parse(text);
        JsonElement err = doc.RootElement.GetProperty("error");
        Assert.Equal(McpErrorCodes.INVALID_PARAMETER, err.GetProperty("code").GetString());
        Assert.Equal(McpErrorMapper.GetPublicMessage(McpErrorCodes.INVALID_PARAMETER), err.GetProperty("message").GetString());
        Assert.Equal("filePath", err.GetProperty("details").GetProperty("parameter").GetString());

        loggerMock.Verify(
            l => l.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                ex,
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    /// <summary>
    /// FromException が各種標準例外を対応する標準エラーコードへ変換し、機密パスやスタックトレースを露出しないことを検証します。
    /// </summary>
    [Theory]
    [MemberData(nameof(ExceptionMappingCases))]
    public void FromException_各種例外発生時_対応する標準エラーコードへ変換し内部詳細を露出しない(
        Exception exception,
        string expectedCode,
        string secretToken)
    {
        // Arrange
        var loggerMock = new Mock<ILogger>();
        loggerMock.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);

        // Act
        CallToolResult sut = McpResponseFormatter.FromException(exception, loggerMock.Object);
        string text = GetSingleText(sut);

        // Assert
        Assert.True(sut.IsError);
        Assert.DoesNotContain(secretToken, text, StringComparison.Ordinal);
        Assert.DoesNotContain("at ", text, StringComparison.Ordinal);

        using JsonDocument doc = JsonDocument.Parse(text);
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(expectedCode, doc.RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    /// <summary>
    /// FromException が未分類の内部例外発生時に ILogger へ Error レベルで記録することを検証します。
    /// </summary>
    [Fact]
    public void FromException_未分類の内部例外発生時_ILoggerへErrorログを記録しスタックトレースを露出しない()
    {
        // Arrange
        var loggerMock = new Mock<ILogger>();
        loggerMock.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        Exception thrown;
        try
        {
            throw new InvalidOperationException("SECRET_DB_CONNECTION_STRING");
        }
        catch (InvalidOperationException ex)
        {
            thrown = ex;
        }

        // Act
        CallToolResult sut = McpResponseFormatter.FromException(thrown, loggerMock.Object);
        string text = GetSingleText(sut);

        // Assert
        Assert.True(sut.IsError);
        Assert.DoesNotContain("SECRET_DB_CONNECTION_STRING", text, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(McpResponseFormatterTests), text, StringComparison.Ordinal);

        loggerMock.Verify(
            l => l.Log(
                LogLevel.Error,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                thrown,
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    public static IEnumerable<object[]> ExceptionMappingCases()
    {
        yield return new object[]
        {
            new KeyNotFoundException("SECRET_KEY_12345"),
            McpErrorCodes.NOT_FOUND,
            "SECRET_KEY_12345",
        };
        yield return new object[]
        {
            new FileNotFoundException("ファイルが見つかりません", @"C:\SecretUsers\private\track.flac"),
            McpErrorCodes.FILE_NOT_FOUND,
            "SecretUsers",
        };
        yield return new object[]
        {
            new DirectoryNotFoundException(@"C:\SecretUsers\private\music"),
            McpErrorCodes.FILE_NOT_FOUND,
            "SecretUsers",
        };
        yield return new object[]
        {
            new FileLockTimeoutException(@"C:\SecretUsers\AppData\tracks.json", TimeSpan.FromSeconds(5)),
            McpErrorCodes.CONFLICT_LOCK_TIMEOUT,
            "SecretUsers",
        };
        yield return new object[]
        {
            new TimeoutException("SECRET_IPC_TIMEOUT"),
            McpErrorCodes.IPC_CONNECTION_FAILED,
            "SECRET_IPC_TIMEOUT",
        };
        yield return new object[]
        {
            new OperationCanceledException("INTERNAL_CANCEL_REASON"),
            McpErrorCodes.OPERATION_CANCELLED,
            "INTERNAL_CANCEL_REASON",
        };
        yield return new object[]
        {
            new InvalidOperationException("INTERNAL_SECRET_DETAIL"),
            McpErrorCodes.INTERNAL_ERROR,
            "INTERNAL_SECRET_DETAIL",
        };
    }

    private static string GetSingleText(CallToolResult result)
    {
        TextContentBlock block = Assert.IsType<TextContentBlock>(Assert.Single(result.Content));
        return block.Text;
    }
}
