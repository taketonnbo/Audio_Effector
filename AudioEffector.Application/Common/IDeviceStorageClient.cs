using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace AudioEffector.Application.Common;

/// <summary>
/// 外部デバイス（リムーバブルドライブまたは MTP 機器）に対するストレージ操作を抽象化するポートインターフェース
/// </summary>
public interface IDeviceStorageClient
{
    /// <summary>
    /// 対象デバイスの接続方式を取得します
    /// </summary>
    ConnectedDeviceKind Kind { get; }

    /// <summary>
    /// デバイスへ接続済み（アクセス可能）かどうかを取得します
    /// </summary>
    bool IsConnected { get; }

    /// <summary>
    /// デバイスへ接続します
    /// </summary>
    void Connect();

    /// <summary>
    /// デバイスから切断します
    /// </summary>
    void Disconnect();

    /// <summary>
    /// 指定されたディレクトリが存在するかどうかを判定します
    /// </summary>
    /// <param name="path">判定対象のディレクトリパス</param>
    /// <returns>存在する場合は <see langword="true"/></returns>
    bool DirectoryExists(string path);

    /// <summary>
    /// 指定されたディレクトリを作成します
    /// </summary>
    /// <param name="path">作成対象のディレクトリパス</param>
    void CreateDirectory(string path);

    /// <summary>
    /// 指定されたディレクトリ直下のサブディレクトリ一覧を取得します
    /// </summary>
    /// <param name="path">走査対象のディレクトリパス</param>
    /// <returns>サブディレクトリパスの列挙</returns>
    IEnumerable<string> GetDirectories(string path);

    /// <summary>
    /// 指定されたディレクトリ直下のファイル一覧を取得します
    /// </summary>
    /// <param name="path">走査対象のディレクトリパス</param>
    /// <returns>ファイルパスの列挙</returns>
    IEnumerable<string> GetFiles(string path);

    /// <summary>
    /// 指定されたファイルが存在するかどうかを判定します
    /// </summary>
    /// <param name="path">判定対象のファイルパス</param>
    /// <returns>存在する場合は <see langword="true"/></returns>
    bool FileExists(string path);

    /// <summary>
    /// デバイス上の指定されたファイルを削除します
    /// </summary>
    /// <param name="path">削除対象のファイルパス</param>
    void DeleteFile(string path);

    /// <summary>
    /// デバイス上の指定されたディレクトリを削除します
    /// </summary>
    /// <param name="path">削除対象のディレクトリパス</param>
    /// <param name="recursive">配下のファイル・サブディレクトリも再帰削除する場合は <see langword="true"/></param>
    void DeleteDirectory(string path, bool recursive = false);

    /// <summary>
    /// ローカルファイルをデバイス上の指定パスへ転送（アップロード）します
    /// </summary>
    /// <param name="sourceFilePath">転送元のローカルファイルパス</param>
    /// <param name="destinationDevicePath">転送先のデバイスファイルパス</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    Task UploadFileAsync(string sourceFilePath, string destinationDevicePath, CancellationToken cancellationToken = default);

    /// <summary>
    /// デバイス上の指定ファイルをローカル PC の保存先パスへダウンロード（逆転送）します
    /// </summary>
    /// <param name="sourceDevicePath">デバイス上の転送元ファイルパス</param>
    /// <param name="destinationLocalPath">ローカル PC の保存先ファイルパス</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    Task DownloadFileAsync(string sourceDevicePath, string destinationLocalPath, CancellationToken cancellationToken = default);

    /// <summary>
    /// 指定パスに対応するストレージの総容量・空き容量を取得します
    /// </summary>
    /// <param name="currentPath">現在表示中のパス</param>
    /// <returns>ストレージ容量情報</returns>
    DeviceStorageSpace GetStorageSpace(string currentPath);

    /// <summary>
    /// 転送または逆転送中に発生した例外が、デバイス切断などの回復不能エラーであるかどうかを判定します
    /// </summary>
    /// <param name="rootOrDestinationPath">基準ルートパスまたは保存先パス</param>
    /// <param name="exception">発生した例外</param>
    /// <returns>回復不能な切断エラーである場合は <see langword="true"/></returns>
    bool IsFatalTransferException(string rootOrDestinationPath, Exception exception);
}
