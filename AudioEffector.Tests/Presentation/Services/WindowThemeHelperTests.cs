using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using AudioEffector.Presentation.Services;
using Xunit;

namespace AudioEffector.Tests.Presentation.Services;

/// <summary>
/// <see cref="WindowThemeHelper"/> の DWM ダークタイトルバー適用ロジック、フォールバック、
/// および非対応環境での安全な例外抑止を検証する単体テストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class WindowThemeHelperTests
{
    private static readonly IntPtr ValidHwnd = new(0x123456);

    /// <summary>
    /// HWND が Zero の場合、DWM 設定デリゲートを呼び出さずに false を返すことを検証します。
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ApplyDarkModeToHandle_HWNDがZeroの場合_呼び出しを行わずfalseを返すこと(bool useDarkMode)
    {
        // Arrange
        int callCount = 0;

        // Act
        bool sut = WindowThemeHelper.ApplyDarkModeToHandle(
            IntPtr.Zero,
            useDarkMode,
            (_, _, _) =>
            {
                callCount++;
                return 0;
            });

        // Assert
        Assert.False(sut);
        Assert.Equal(0, callCount);
    }

    /// <summary>
    /// 属性 20 が HRESULT 0 で成功する場合、フォールバック属性 19 を呼び出さず true を返すことを検証します。
    /// </summary>
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void ApplyDarkModeToHandle_属性20が成功する場合_フォールバックせずtrueを返すこと(bool useDarkMode, int expectedValue)
    {
        // Arrange
        var calls = new List<(IntPtr Hwnd, int Attribute, int Value)>();

        // Act
        bool sut = WindowThemeHelper.ApplyDarkModeToHandle(
            ValidHwnd,
            useDarkMode,
            (hwnd, attribute, value) =>
            {
                calls.Add((hwnd, attribute, value));
                return 0;
            });

        // Assert
        Assert.True(sut);
        Assert.Single(calls);
        Assert.Equal((ValidHwnd, WindowThemeHelper.DwmwaUseImmersiveDarkMode, expectedValue), calls[0]);
    }

    /// <summary>
    /// 属性 20 が非ゼロ HRESULT を返した場合、旧属性 19 へフォールバックし、成功時に true を返すことを検証します。
    /// </summary>
    [Fact]
    public void ApplyDarkModeToHandle_属性20が失敗し属性19が成功する場合_フォールバックしてtrueを返すこと()
    {
        // Arrange
        var calls = new List<(IntPtr Hwnd, int Attribute, int Value)>();

        // Act
        bool sut = WindowThemeHelper.ApplyDarkModeToHandle(
            ValidHwnd,
            useDarkMode: true,
            (hwnd, attribute, value) =>
            {
                calls.Add((hwnd, attribute, value));
                return attribute == WindowThemeHelper.DwmwaUseImmersiveDarkMode ? unchecked((int)0x80070057) : 0;
            });

        // Assert
        Assert.True(sut);
        Assert.Equal(2, calls.Count);
        Assert.Equal((ValidHwnd, WindowThemeHelper.DwmwaUseImmersiveDarkMode, 1), calls[0]);
        Assert.Equal((ValidHwnd, WindowThemeHelper.DwmwaUseImmersiveDarkModeBefore20H1, 1), calls[1]);
    }

    /// <summary>
    /// 属性 20・19 の双方が非ゼロ HRESULT を返した場合、false を返すことを検証します。
    /// </summary>
    [Fact]
    public void ApplyDarkModeToHandle_両属性が非ゼロHRESULTを返す場合_falseを返すこと()
    {
        // Arrange
        int callCount = 0;

        // Act
        bool sut = WindowThemeHelper.ApplyDarkModeToHandle(
            ValidHwnd,
            useDarkMode: true,
            (_, _, _) =>
            {
                callCount++;
                return unchecked((int)0x80004005);
            });

        // Assert
        Assert.False(sut);
        Assert.Equal(2, callCount);
    }

    /// <summary>
    /// 非対応環境などで相互運用例外が発生した場合、例外を外へ送出せず false を返すことを検証します。
    /// </summary>
    [Theory]
    [MemberData(nameof(GetUnsupportedEnvironmentExceptions))]
    public void ApplyDarkModeToHandle_相互運用例外が発生した場合_例外を抑止してfalseを返すこと(Exception exception)
    {
        // Arrange
        // (exception は MemberData から供給)

        // Act
        bool sut = WindowThemeHelper.ApplyDarkModeToHandle(
            ValidHwnd,
            useDarkMode: true,
            (_, _, _) => throw exception);

        // Assert
        Assert.False(sut);
    }

    /// <summary>
    /// 非対応環境で発生し得る相互運用例外一覧を返します。
    /// </summary>
    /// <returns>例外インスタンスのテストデータ</returns>
    public static TheoryData<Exception> GetUnsupportedEnvironmentExceptions()
    {
        return new TheoryData<Exception>
        {
            new DllNotFoundException("dwmapi.dll not found"),
            new EntryPointNotFoundException("DwmSetWindowAttribute not found"),
            Marshal.GetExceptionForHR(unchecked((int)0x80263001))!,
            new PlatformNotSupportedException("Unsupported OS"),
            new NotSupportedException("Operation not supported")
        };
    }
}
