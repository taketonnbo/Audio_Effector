using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using AudioEffector.Infrastructure.Logging;
using NLog;
using NLog.Config;
using NLog.Targets;
using Xunit;

namespace AudioEffector.Infrastructure.Tests.Logging;

/// <summary>
/// <see cref="LogConfigurationManager"/> による NLog ログ出力レベル・出力先ディレクトリの動的更新とエラー時フォールバックを検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class LogConfigurationManagerTests : IDisposable
{
    private readonly string _tempRoot;

    public LogConfigurationManagerTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"AudioEffector_LogConfig_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    private sealed class NLogConfigScope : IDisposable
    {
        public LoggingConfiguration Config { get; }
        public FileTarget FileTarget { get; }
        public DebuggerTarget DebugTarget { get; }
        public LoggingRule Rule { get; }

        public NLogConfigScope()
        {
            Config = new LoggingConfiguration();
            FileTarget = new FileTarget("logfile")
            {
                FileName = "logs/app.log",
                ArchiveFileName = "logs/app.{#}.log",
            };
            DebugTarget = new DebuggerTarget("debugger");
            Config.AddTarget(FileTarget);
            Config.AddTarget(DebugTarget);

            Rule = new LoggingRule("*", LogLevel.Info, FileTarget);
            Rule.Targets.Add(DebugTarget);
            Config.LoggingRules.Add(Rule);
        }

        public void Dispose()
        {
            FileTarget.Dispose();
            DebugTarget.Dispose();
        }
    }

    /// <summary>
    /// Trace / Debug / Info / Warn / Error / Off の各レベルを指定した場合、NLog の LoggingRule 最小レベルが動的に更新され再構成アクションが呼ばれることを検証します。
    /// </summary>
    [Theory]
    [InlineData("Trace", true, true, true, true, true)]
    [InlineData("Debug", false, true, true, true, true)]
    [InlineData("Info", false, false, true, true, true)]
    [InlineData("Warn", false, false, false, true, true)]
    [InlineData("Error", false, false, false, false, true)]
    [InlineData("Off", false, false, false, false, false)]
    public void ApplyConfiguration_各ログレベル指定時_LoggingRuleの有効レベルが動的更新されること(
        string level,
        bool expectTrace,
        bool expectDebug,
        bool expectInfo,
        bool expectWarn,
        bool expectError)
    {
        // Arrange
        string defaultLogsDir = Path.Combine(_tempRoot, "DefaultLogs");
        using var scope = new NLogConfigScope();
        int reconfigCount = 0;
        var sut = new LogConfigurationManager(defaultLogsDir, () => scope.Config, () => reconfigCount++);

        // Act
        var result = sut.ApplyConfiguration(level, null);

        // Assert
        Assert.True(result.Succeeded);
        Assert.False(result.UsedFallbackDirectory);
        Assert.Equal(level, result.AppliedLogLevel);
        Assert.Equal(level, sut.CurrentLogLevel);
        Assert.Equal(1, reconfigCount);
        Assert.Equal(expectTrace, scope.Rule.IsLoggingEnabledForLevel(LogLevel.Trace));
        Assert.Equal(expectDebug, scope.Rule.IsLoggingEnabledForLevel(LogLevel.Debug));
        Assert.Equal(expectInfo, scope.Rule.IsLoggingEnabledForLevel(LogLevel.Info));
        Assert.Equal(expectWarn, scope.Rule.IsLoggingEnabledForLevel(LogLevel.Warn));
        Assert.Equal(expectError, scope.Rule.IsLoggingEnabledForLevel(LogLevel.Error));
    }

    /// <summary>
    /// カスタムログディレクトリを指定した場合、ディレクトリが自動作成され FileTarget の FileName と ArchiveFileName が更新されることを検証します。
    /// </summary>
    [Fact]
    public void ApplyConfiguration_カスタムログ保存先指定時_FileTarget出力先とアーカイブパスが更新されること()
    {
        // Arrange
        string defaultLogsDir = Path.Combine(_tempRoot, "DefaultLogs2");
        string customLogsDir = Path.Combine(_tempRoot, "CustomLogs");
        using var scope = new NLogConfigScope();
        var sut = new LogConfigurationManager(defaultLogsDir, () => scope.Config, () => { });

        // Act
        var result = sut.ApplyConfiguration("Debug", customLogsDir);

        // Assert
        Assert.True(result.Succeeded);
        Assert.False(result.UsedFallbackDirectory);
        Assert.True(sut.IsCustomLogDirectory);
        Assert.Equal(customLogsDir, result.EffectiveLogDirectory);
        Assert.Equal(customLogsDir, sut.CurrentLogDirectory);
        Assert.True(Directory.Exists(customLogsDir));

        string renderedFileName = scope.FileTarget.FileName.Render(LogEventInfo.CreateNullEvent());
        Assert.Equal(Path.Combine(customLogsDir, "app.log"), renderedFileName);
        Assert.NotNull(scope.FileTarget.ArchiveFileName);
        string renderedArchiveFileName = scope.FileTarget.ArchiveFileName!.Render(LogEventInfo.CreateNullEvent());
        Assert.StartsWith(customLogsDir, renderedArchiveFileName, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith(".log", renderedArchiveFileName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 不正なログレベル文字列を指定した場合、既定の Info へ安全にフォールバックされることを検証します。
    /// </summary>
    [Fact]
    public void ApplyConfiguration_不正なログレベル文字列指定時_Infoへフォールバックすること()
    {
        // Arrange
        string defaultLogsDir = Path.Combine(_tempRoot, "DefaultLogs3");
        using var scope = new NLogConfigScope();
        var sut = new LogConfigurationManager(defaultLogsDir, () => scope.Config, () => { });

        // Act
        var result = sut.ApplyConfiguration("UnknownLevel", null);

        // Assert
        Assert.True(result.Succeeded);
        Assert.Equal("Info", result.AppliedLogLevel);
        Assert.False(scope.Rule.IsLoggingEnabledForLevel(LogLevel.Debug));
        Assert.True(scope.Rule.IsLoggingEnabledForLevel(LogLevel.Info));
    }

    /// <summary>
    /// 無効なパスをログ保存先に指定した場合、例外でクラッシュせず既定ディレクトリへフォールバックすることを検証します。
    /// </summary>
    [Fact]
    public void ApplyConfiguration_無効な保存先パス指定時_既定ログディレクトリへフォールバックすること()
    {
        // Arrange
        string defaultLogsDir = Path.Combine(_tempRoot, "DefaultLogs4");
        using var scope = new NLogConfigScope();
        var sut = new LogConfigurationManager(defaultLogsDir, () => scope.Config, () => { });

        // Act
        var result = sut.ApplyConfiguration("Warn", "Z:\0invalid\\logs");

        // Assert
        Assert.True(result.Succeeded);
        Assert.True(result.UsedFallbackDirectory);
        Assert.False(sut.IsCustomLogDirectory);
        Assert.Equal(defaultLogsDir, result.EffectiveLogDirectory);
        Assert.False(string.IsNullOrWhiteSpace(result.WarningMessage));
        Assert.Equal(Path.Combine(defaultLogsDir, "app.log"), scope.FileTarget.FileName.Render(LogEventInfo.CreateNullEvent()));
    }

    /// <summary>
    /// Off から Debug へ復帰させた際、すべての有効レベル（Debug 以上）が再度有効化されることを検証します。
    /// </summary>
    [Fact]
    public void ApplyConfiguration_OffからDebugへ復帰時_Debug以上のレベルが再有効化されること()
    {
        // Arrange
        string defaultLogsDir = Path.Combine(_tempRoot, "DefaultLogsOffResume");
        using var scope = new NLogConfigScope();
        var sut = new LogConfigurationManager(defaultLogsDir, () => scope.Config, () => { });

        // Act
        sut.ApplyConfiguration("Off", null);
        bool enabledDuringOff = scope.Rule.IsLoggingEnabledForLevel(LogLevel.Error);
        var resumed = sut.ApplyConfiguration("Debug", null);

        // Assert
        Assert.False(enabledDuringOff);
        Assert.True(resumed.Succeeded);
        Assert.Equal("Debug", sut.CurrentLogLevel);
        Assert.False(scope.Rule.IsLoggingEnabledForLevel(LogLevel.Trace));
        Assert.True(scope.Rule.IsLoggingEnabledForLevel(LogLevel.Debug));
        Assert.True(scope.Rule.IsLoggingEnabledForLevel(LogLevel.Error));
    }

    /// <summary>
    /// ディレクトリ名に NLog レイアウト記法（${...}）を含むパスを指定した場合でも、例外を送出せず安全に適用されることを検証します。
    /// </summary>
    [Fact]
    public void ApplyConfiguration_レイアウト記法を含むパス指定時_NLog例外なくリテラル適用されること()
    {
        // Arrange
        string defaultLogsDir = Path.Combine(_tempRoot, "DefaultLogsDollar");
        string dollarLogsDir = Path.Combine(_tempRoot, "Logs_${custom_var}");
        using var scope = new NLogConfigScope();
        var sut = new LogConfigurationManager(defaultLogsDir, () => scope.Config, () => { });

        // Act
        var result = sut.ApplyConfiguration("Info", dollarLogsDir);

        // Assert
        Assert.True(result.Succeeded);
        Assert.False(result.UsedFallbackDirectory);
        Assert.Equal(dollarLogsDir, result.EffectiveLogDirectory);
        Assert.Equal(Path.Combine(dollarLogsDir, "app.log"), scope.FileTarget.FileName.Render(LogEventInfo.CreateNullEvent()));
        Assert.Equal(Path.Combine(dollarLogsDir, "app.log"), scope.FileTarget.ArchiveFileName!.Render(LogEventInfo.CreateNullEvent()));
    }

    /// <summary>
    /// LoggingConfiguration が null の環境でも例外を投げずに状態更新できることを検証します。
    /// </summary>
    [Fact]
    public void ApplyConfiguration_NLog構成がnullの場合_例外なく状態更新されること()
    {
        // Arrange
        string defaultLogsDir = Path.Combine(_tempRoot, "DefaultLogsNullCfg");
        int reconfigCount = 0;
        var sut = new LogConfigurationManager(defaultLogsDir, () => null, () => reconfigCount++);

        // Act
        var result = sut.ApplyConfiguration("Trace", null);

        // Assert
        Assert.True(result.Succeeded);
        Assert.Equal("Trace", sut.CurrentLogLevel);
        Assert.Equal(defaultLogsDir, sut.CurrentLogDirectory);
        Assert.Equal(0, reconfigCount);
    }

    /// <summary>
    /// fallbackToDefaultOnError に false を指定して無効パスを渡した場合、現行のカスタムディレクトリを変更せず失敗を返すことを検証します。
    /// </summary>
    [Fact]
    public void ApplyConfiguration_フォールバック無効で無効パス指定時_現行設定を維持して失敗を返すこと()
    {
        // Arrange
        string defaultLogsDir = Path.Combine(_tempRoot, "DefaultLogsNoFallback");
        string validCustomDir = Path.Combine(_tempRoot, "ValidCustomLogs");
        using var scope = new NLogConfigScope();
        var sut = new LogConfigurationManager(defaultLogsDir, () => scope.Config, () => { });
        sut.ApplyConfiguration("Debug", validCustomDir);

        // Act
        var result = sut.ApplyConfiguration("Debug", "Z:\0invalid\\logs", fallbackToDefaultOnError: false);

        // Assert
        Assert.False(result.Succeeded);
        Assert.False(result.UsedFallbackDirectory);
        Assert.True(sut.IsCustomLogDirectory);
        Assert.Equal(validCustomDir, sut.CurrentLogDirectory);
        Assert.Equal(Path.Combine(validCustomDir, "app.log"), scope.FileTarget.FileName.Render(LogEventInfo.CreateNullEvent()));
    }

    /// <summary>
    /// ApplyConfiguration 適用時に日次ローテーション・日付付きアーカイブサフィックス・UTF-8・KeepFileOpen=false・保持世代数が設定され、
    /// 日付跨ぎ後も前日の INFO/WARN/ERROR ログが上書き・欠落せず保全されることを検証します（#1253）。
    /// </summary>
    [Fact]
    public void ApplyConfiguration_日付跨ぎローテーション発生時_前日のINFOとWARNログが日付付きアーカイブへ保全されること()
    {
        // Arrange
        string defaultLogsDir = Path.Combine(_tempRoot, "DefaultLogsRollover");
        string customLogsDir = Path.Combine(_tempRoot, "RolloverLogs");
        using var logFactory = new LogFactory();
        var config = new LoggingConfiguration(logFactory);
        using var fileTarget = new FileTarget("logfile")
        {
            FileName = "logs/app.log",
            Layout = "${longdate} | ${level:uppercase=true} | ${logger} | ${message} ${exception:format=tostring}",
        };
        config.AddTarget(fileTarget);
        config.AddRule(LogLevel.Info, LogLevel.Fatal, fileTarget);
        logFactory.Configuration = config;

        var sut = new LogConfigurationManager(defaultLogsDir, () => logFactory.Configuration, logFactory.ReconfigExistingLoggers);

        // Act 1: 構成を適用し、1 日目の INFO / WARN ログを出力
        var result = sut.ApplyConfiguration("Info", customLogsDir);
        Assert.True(result.Succeeded);
        Assert.Equal(FileArchivePeriod.Day, fileTarget.ArchiveEvery);
        Assert.Equal("_{1:yyyyMMdd}_{0:00}", fileTarget.ArchiveSuffixFormat);
        Assert.False(fileTarget.KeepFileOpen);
        Assert.Equal(Encoding.UTF8, fileTarget.Encoding);
        Assert.True(fileTarget.MaxArchiveFiles >= 14);

        var logger = logFactory.GetLogger("RolloverTest");
        logger.Info("起動テストログ");
        logger.Warn("0 バイト破損ファイルスキップ (file=corrupted_zero_byte.wav)");
        logFactory.Flush();

        string activeLogPath = Path.Combine(customLogsDir, "app.log");
        Assert.True(File.Exists(activeLogPath));

        // 1 日目のログファイルのタイムスタンプを前日へ設定しつつ、翌日タイムスタンプのイベントで日付跨ぎを模擬
        DateTime baseNow = DateTime.Now;
        DateTime yesterdayUtc = baseNow.Date.AddDays(-1).AddHours(23).AddMinutes(55).ToUniversalTime();
        File.SetCreationTimeUtc(activeLogPath, yesterdayUtc);
        File.SetLastWriteTimeUtc(activeLogPath, yesterdayUtc);

        // Act 2: 翌日タイムスタンプのログを出力して日次ローテーションを発火させる
        var nextDayEvent = new LogEventInfo(LogLevel.Info, "RolloverTest", "終了テストログ")
        {
            TimeStamp = baseNow.Date.AddDays(1).AddHours(1).AddMinutes(16),
        };
        logger.Log(nextDayEvent);
        logFactory.Flush();

        // Assert: 当日ログは app.log に、前日の INFO / WARN ログは日付付きアーカイブに上書き・欠落なく残ること
        string activeContent = File.ReadAllText(activeLogPath, Encoding.UTF8);
        Assert.Contains("終了テストログ", activeContent, StringComparison.Ordinal);

        string[] archivedFiles = Directory.GetFiles(customLogsDir, "app_*.log");
        Assert.NotEmpty(archivedFiles);
        Assert.All(archivedFiles, path =>
            Assert.Matches(@"^app_\d{8}_\d{2}\.log$", Path.GetFileName(path)));
        string archivedContent = string.Join(Environment.NewLine, archivedFiles.Select(path => File.ReadAllText(path, Encoding.UTF8)));
        Assert.Contains("起動テストログ", archivedContent, StringComparison.Ordinal);
        Assert.Contains("corrupted_zero_byte.wav", archivedContent, StringComparison.Ordinal);
        Assert.Contains("| WARN |", archivedContent, StringComparison.Ordinal);
    }

    /// <summary>
    /// 製品同梱の AudioEffector/nlog.config が UTF-8・KeepFileOpen=false・日次日付付きアーカイブ設定を備え、
    /// NLog の XmlLoggingConfiguration としてエラーなく読み込めることを検証します（#1253）。
    /// </summary>
    [Fact]
    public void NLogConfig_製品設定ファイル_日付付きローテーションと非ロック設定が構成されていること()
    {
        // Arrange
        string? dir = AppContext.BaseDirectory;
        string? nlogConfigPath = null;
        while (!string.IsNullOrWhiteSpace(dir))
        {
            string candidate = Path.Combine(dir, "AudioEffector", "nlog.config");
            if (File.Exists(candidate))
            {
                nlogConfigPath = candidate;
                break;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        Assert.NotNull(nlogConfigPath);

        // Act
        XDocument doc = XDocument.Load(nlogConfigPath!);
        XElement? fileTarget = doc
            .Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "target" && string.Equals((string?)e.Attribute("name"), "logfile", StringComparison.Ordinal));

        using var logFactory = new LogFactory();
        var loadedConfig = new XmlLoggingConfiguration(nlogConfigPath!, logFactory);
        var loadedFileTarget = loadedConfig.FindTargetByName<FileTarget>("logfile");

        // Assert
        Assert.NotNull(fileTarget);
        Assert.Equal("${specialfolder:folder=LocalApplicationData}/AudioEffector/logs/app.log", (string?)fileTarget!.Attribute("fileName"));
        Assert.Equal("${specialfolder:folder=LocalApplicationData}/AudioEffector/logs/app.log", (string?)fileTarget.Attribute("archiveFileName"));
        Assert.Equal("utf-8", (string?)fileTarget.Attribute("encoding"));
        Assert.Equal("false", (string?)fileTarget.Attribute("keepFileOpen"));
        Assert.Equal("Day", (string?)fileTarget.Attribute("archiveEvery"));
        Assert.Equal("_{1:yyyyMMdd}_{0:00}", (string?)fileTarget.Attribute("archiveSuffixFormat"));
        Assert.True(int.TryParse((string?)fileTarget.Attribute("maxArchiveFiles"), out int maxArchives) && maxArchives >= 14);

        Assert.NotNull(loadedFileTarget);
        Assert.Equal(FileArchivePeriod.Day, loadedFileTarget!.ArchiveEvery);
        Assert.Equal("_{1:yyyyMMdd}_{0:00}", loadedFileTarget.ArchiveSuffixFormat);
        Assert.False(loadedFileTarget.KeepFileOpen);
        Assert.Equal(Encoding.UTF8, loadedFileTarget.Encoding);
        Assert.True(loadedFileTarget.MaxArchiveFiles >= 14);
    }

    /// <summary>
    /// ResolveDefaultLogDirectory が LocalApplicationData 配下の AudioEffector\logs を返すことを検証します
    /// </summary>
    [Fact]
    public void ResolveDefaultLogDirectory_既定呼び出し時_LocalAppData配下のlogsパスを返すこと()
    {
        // Act
        string actual = LogConfigurationManager.ResolveDefaultLogDirectory();
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        // Assert
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            Assert.Equal(Path.Combine(localAppData, "AudioEffector", "logs"), actual);
        }
        else
        {
            Assert.Equal(Path.Combine(AppContext.BaseDirectory, "logs"), actual);
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            try
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
            catch
            {
                // 一時ディレクトリ削除失敗はテスト結果へ影響させない
            }
        }
    }
}
