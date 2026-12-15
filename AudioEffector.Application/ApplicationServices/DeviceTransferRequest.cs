using System;
using System.Collections.Generic;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// 接続機器への楽曲一括転送リクエストモデル
/// </summary>
/// <param name="Tracks">転送対象トラックのコレクション</param>
/// <param name="DestinationFolder">転送先ルートフォルダパス</param>
/// <param name="TargetDevice">転送先デバイスクライアント（省略時は既定ゲートウェイ経由で転送）</param>
/// <param name="PcAlbums">PC 側アルバム一覧（代表アーティスト解決・衝突回避用、任意）</param>
/// <param name="TranscodeOptions">音声フォーマット変換オプション（省略時は現在設定から取得）</param>
/// <param name="LrcTransferOptions">種別別 `.lrc` 同梱オプション（省略時は現在設定から取得）</param>
/// <param name="Progress">全体進捗通知</param>
/// <param name="DetailProgress">詳細進捗通知（件数・曲名・フェーズ）</param>
/// <param name="DeviceRootPath">境界検証用のデバイスルートパス（指定時はルート配下以外への転送を拒否）</param>
public sealed record DeviceTransferRequest(
    IEnumerable<Track> Tracks,
    string DestinationFolder,
    IDeviceStorageClient? TargetDevice = null,
    IReadOnlyList<Album>? PcAlbums = null,
    AudioTranscodeOptions? TranscodeOptions = null,
    LrcTransferOptions? LrcTransferOptions = null,
    IProgress<double>? Progress = null,
    IProgress<TransferProgressInfo>? DetailProgress = null,
    string? DeviceRootPath = null);
