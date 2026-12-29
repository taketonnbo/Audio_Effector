using System;
using System.IO;
using System.Reflection;
using System.Text;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Tests.Presentation.Helpers;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="AboutDialogViewModel"/> のバージョン情報整形・ライセンスファイル読込・不在時フォールバック・
/// コピー処理・タブ切替ロジックを検証する単体テストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class AboutDialogViewModelTests
{
    /// <summary>
    /// InformationalVersion が null の場合、アセンブリの Version が返却されること、
    /// および null アセンブリ指定時に「不明」を返すことを検証します。
    /// </summary>
    [Fact]
    public void ResolveVersionDisplay_対象アセンブリ指定時_有効なバージョン文字列を返すこと()
    {
        // Arrange
        Assembly assembly = typeof(AboutDialogViewModel).Assembly;

        // Act
        string actual = AboutDialogViewModel.ResolveVersionDisplay(assembly);
        string fallback = AboutDialogViewModel.ResolveVersionDisplay(null);

        // Assert
        Assert.False(string.IsNullOrWhiteSpace(actual));
        Assert.NotEqual("不明", actual);
        Assert.Equal("不明", fallback);
    }

    /// <summary>
    /// FormatVersionDisplay が InformationalVersion のメタデータ短縮・通常文字列・Version フォールバック・
    /// 未指定時フォールバックの各分岐を正しく整形することを検証します。
    /// </summary>
    [Theory]
    [InlineData("0.1.0-beta.1+abcdef1234567890", "0.1.0.0", "0.1.0-beta.1 (abcdef1)")]
    [InlineData("0.1.0-beta.1", "0.1.0.0", "0.1.0-beta.1")]
    [InlineData("0.1.0", "0.1.0.0", "0.1.0")]
    [InlineData("1.2.3+abcdef1234567890", "1.0.0.0", "1.2.3 (abcdef1)")]
    [InlineData("1.2.3+abc12", "1.0.0.0", "1.2.3 (abc12)")]
    [InlineData("2.0.0-beta.1", "1.0.0.0", "2.0.0-beta.1")]
    [InlineData(null, "1.4.5.0", "1.4.5.0")]
    [InlineData("   ", null, "不明")]
    public void FormatVersionDisplay_各バージョン形式指定時_期待する表示文字列を返すこと(
        string? informationalVersion,
        string? fallbackVersionText,
        string expected)
    {
        // Arrange
        Version? fallbackVersion = fallbackVersionText != null ? Version.Parse(fallbackVersionText) : null;

        // Act
        string actual = AboutDialogViewModel.FormatVersionDisplay(informationalVersion, fallbackVersion);

        // Assert
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// LICENSE および THIRD-PARTY-NOTICES.md が存在する場合、UTF-8 本文が正しく読み込まれ
    /// フォールバックフラグが false になることを検証します。
    /// </summary>
    [Fact]
    public void 文書読込_ライセンスファイル存在時_本文が読み込まれフォールバックにならないこと()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"ae_about_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            const string licenseBody = "MIT License\nCopyright Test";
            const string noticesBody = "# Third-Party Notices\n- NAudio (MIT)";
            File.WriteAllText(Path.Combine(tempDir, AboutDialogViewModel.LicenseFileName), licenseBody, Encoding.UTF8);
            File.WriteAllText(Path.Combine(tempDir, AboutDialogViewModel.ThirdPartyNoticesFileName), noticesBody, Encoding.UTF8);

            // Act
            var sut = new AboutDialogViewModel(tempDir, typeof(AboutDialogViewModel).Assembly, toastService: null, clipboardWriter: null);

            // Assert
            Assert.False(sut.IsLicenseFallback);
            Assert.False(sut.IsThirdPartyNoticesFallback);
            Assert.Equal(licenseBody, sut.LicenseText);
            Assert.Equal(noticesBody, sut.ThirdPartyNoticesText);
            Assert.Equal("Audio Effector", sut.AppName);
            Assert.False(string.IsNullOrWhiteSpace(sut.RuntimeDisplay));
            Assert.False(string.IsNullOrWhiteSpace(sut.OsDisplay));
            Assert.False(string.IsNullOrWhiteSpace(sut.CopyrightDisplay));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>
    /// LICENSE および THIRD-PARTY-NOTICES.md が存在しないディレクトリを指定した場合、
    /// 例外を送出せず安全なフォールバック案内文が表示されることを検証します。
    /// </summary>
    [Fact]
    public void 文書読込_ライセンスファイル不在時_例外を送出せずフォールバック案内を返すこと()
    {
        // Arrange
        string missingDir = Path.Combine(Path.GetTempPath(), $"ae_about_missing_{Guid.NewGuid():N}");

        // Act
        var sut = new AboutDialogViewModel(missingDir, typeof(AboutDialogViewModel).Assembly, toastService: null, clipboardWriter: null);

        // Assert
        Assert.True(sut.IsLicenseFallback);
        Assert.True(sut.IsThirdPartyNoticesFallback);
        Assert.Equal(AboutDialogViewModel.LicenseFallbackMessage, sut.LicenseText);
        Assert.Equal(AboutDialogViewModel.ThirdPartyNoticesFallbackMessage, sut.ThirdPartyNoticesText);
    }

    /// <summary>
    /// バージョン情報コピー成功時にクリップボード書込と成功トースト通知が行われること、
    /// および失敗時にエラートースト通知が行われることを検証します。
    /// </summary>
    [Fact]
    public void TryCopyVersionInfo_成功時と失敗時_クリップボード書込とトースト種別が正しいこと()
    {
        // Arrange
        string? copied = null;
        using var successToast = new FakeToastService();
        var successVm = new AboutDialogViewModel(
            baseDirectory: Path.GetTempPath(),
            targetAssembly: typeof(AboutDialogViewModel).Assembly,
            toastService: successToast,
            clipboardWriter: text =>
            {
                copied = text;
                return true;
            });

        using var failureToast = new FakeToastService();
        var failureVm = new AboutDialogViewModel(
            baseDirectory: Path.GetTempPath(),
            targetAssembly: typeof(AboutDialogViewModel).Assembly,
            toastService: failureToast,
            clipboardWriter: _ => false);

        // Act
        bool success = successVm.TryCopyVersionInfo();
        bool failure = failureVm.TryCopyVersionInfo();

        // Assert
        Assert.True(success);
        Assert.NotNull(copied);
        Assert.Contains("Audio Effector", copied!, StringComparison.Ordinal);
        Assert.Contains("Runtime:", copied!, StringComparison.Ordinal);
        Assert.Contains("OS:", copied!, StringComparison.Ordinal);
        Assert.Equal(ToastType.Success, Assert.Single(successToast.Calls).Type);

        Assert.False(failure);
        Assert.Equal(ToastType.Error, Assert.Single(failureToast.Calls).Type);
    }

    /// <summary>
    /// タブ選択プロパティの切り替えにより、LICENSE タブとサードパーティ通知タブの選択状態が排他的に連動することを検証します。
    /// </summary>
    [Fact]
    public void タブ切替_プロパティ更新時_排他的に選択状態が切り替わること()
    {
        // Arrange
        var sut = new AboutDialogViewModel(
            baseDirectory: Path.GetTempPath(),
            targetAssembly: typeof(AboutDialogViewModel).Assembly,
            toastService: null,
            clipboardWriter: null);

        Assert.Equal(0, sut.SelectedDocumentTabIndex);
        Assert.True(sut.IsLicenseTabSelected);
        Assert.False(sut.IsThirdPartyNoticesTabSelected);

        // Act
        sut.IsThirdPartyNoticesTabSelected = true;

        // Assert
        Assert.Equal(1, sut.SelectedDocumentTabIndex);
        Assert.False(sut.IsLicenseTabSelected);
        Assert.True(sut.IsThirdPartyNoticesTabSelected);

        // Act
        sut.IsLicenseTabSelected = true;

        // Assert
        Assert.Equal(0, sut.SelectedDocumentTabIndex);
        Assert.True(sut.IsLicenseTabSelected);
        Assert.False(sut.IsThirdPartyNoticesTabSelected);
    }
}
