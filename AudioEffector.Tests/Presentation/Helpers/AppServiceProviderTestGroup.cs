using Xunit;

namespace AudioEffector.Tests.Presentation.Helpers;

/// <summary>
/// 静的プロパティ <see cref="App.ServiceProvider"/> を参照または一時差し替えするテストクラス同士を直列化するための xUnit コレクション定義。
/// 無関係なテストコレクションとの並列実行は維持するため、<c>DisableParallelization</c> は既定値（<see langword="false"/>）とします。
/// </summary>
[CollectionDefinition(Name)]
public sealed class AppServiceProviderTestGroup
{
    /// <summary>
    /// xUnit コレクション名。
    /// </summary>
    public const string Name = "AppServiceProvider";
}
