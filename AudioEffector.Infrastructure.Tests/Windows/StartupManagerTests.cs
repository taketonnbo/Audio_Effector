using System;
using AudioEffector.Infrastructure.Windows;

namespace AudioEffector.Infrastructure.Tests.Windows;

/// <summary>
/// <see cref="StartupManager"/> の自動起動コマンド整形処理を検証する単体テストクラス。
/// </summary>
[Trait("Category", "Unit")]
public sealed class StartupManagerTests
{
    /// <summary>
    /// 空白を含むパスや通常パスがダブルクォートで囲まれ、既クォート済みパスは二重クォートされないことを検証します。
    /// </summary>
    [Theory]
    [InlineData(
        @"C:\Program Files\AudioEffector\AudioEffector.exe",
        "\"C:\\Program Files\\AudioEffector\\AudioEffector.exe\"")]
    [InlineData(
        @"C:\Tools\AudioEffector.exe",
        "\"C:\\Tools\\AudioEffector.exe\"")]
    [InlineData(
        "  C:\\Program Files\\AudioEffector\\AudioEffector.exe  ",
        "\"C:\\Program Files\\AudioEffector\\AudioEffector.exe\"")]
    [InlineData(
        "\"C:\\Program Files\\AudioEffector\\AudioEffector.exe\"",
        "\"C:\\Program Files\\AudioEffector\\AudioEffector.exe\"")]
    [InlineData(
        "  \"C:\\Program Files\\AudioEffector\\AudioEffector.exe\"  ",
        "\"C:\\Program Files\\AudioEffector\\AudioEffector.exe\"")]
    public void FormatAutoStartCommand_各種パス指定時_適切にダブルクォートされる(string input, string expected)
    {
        // Act
        string actual = StartupManager.FormatAutoStartCommand(input);

        // Assert
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// null・空文字・空白のみのパス指定時に例外が送出されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void FormatAutoStartCommand_空または空白のみ_例外を送出する(string? input)
    {
        // Act & Assert
        Assert.ThrowsAny<ArgumentException>(() => StartupManager.FormatAutoStartCommand(input!));
    }
}
