#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""システムテスト用の固定音源・LRC フィクスチャ生成スクリプト。

ローカル環境の既存音楽ファイルに一切依存・干渉せず、再現性のあるシステムテストを実行できるよう、
.agent_logs/system_tests/fixtures/ 配下へ以下の固定データセットを標準ライブラリのみで生成する:
  - 複数アルバム分の短い正弦波 WAV（44.1kHz / 16bit / Stereo）
  - シーク・3 秒ルール・歌詞追従検証用の長尺正弦波 WAV（30 秒）および複数タイムタグ付き .lrc
  - 最小 ID3v2.3 ヘッダ + MPEG-1 Layer III フレームを含む有効 MP3 ファイル
  - 日本語・記号・括弧を含むファイル名および対応 .lrc 歌詞ファイル
  - タグ欠損 WAV ファイル
  - 0 バイト破損ファイル（WAV / MP3）
"""

from __future__ import annotations

import argparse
import hashlib
import json
import math
import os
import shutil
import stat
import struct
import sys
import time
import wave
from pathlib import Path
from typing import Any, Callable


SAMPLE_RATE = 44100
CHANNELS = 2
SAMPLE_WIDTH = 2  # 16-bit PCM


def _generate_sine_wav(
    path: Path,
    frequency_hz: float,
    duration_sec: float = 1.0,
    amplitude: float = 0.25,
    info_tags: dict[str, str] | None = None,
) -> None:
    """正弦波 PCM WAV ファイルを生成する。任意で RIFF LIST/INFO チャンクを付与する。"""
    path.parent.mkdir(parents=True, exist_ok=True)
    num_frames = int(SAMPLE_RATE * duration_sec)
    frames = bytearray()
    max_amp = int(32767 * amplitude)
    two_pi_f = 2.0 * math.pi * frequency_hz

    for i in range(num_frames):
        sample = int(max_amp * math.sin(two_pi_f * (i / SAMPLE_RATE)))
        frames.extend(struct.pack("<hh", sample, sample))

    with wave.open(str(path), "wb") as wf:
        wf.setnchannels(CHANNELS)
        wf.setsampwidth(SAMPLE_WIDTH)
        wf.setframerate(SAMPLE_RATE)
        wf.writeframes(bytes(frames))

    if info_tags:
        _append_riff_info_chunk(path, info_tags)


def _append_riff_info_chunk(path: Path, info_tags: dict[str, str]) -> None:
    """既存 WAV ファイル末尾に RIFF LIST/INFO メタデータチャンクを追記し RIFF サイズを更新する。"""
    subchunks = bytearray()
    for tag_id, value in info_tags.items():
        if len(tag_id) != 4:
            continue
        encoded = value.encode("utf-8") + b"\x00"
        size = len(encoded)
        subchunks.extend(tag_id.encode("ascii"))
        subchunks.extend(struct.pack("<I", size))
        subchunks.extend(encoded)
        if size % 2 == 1:
            subchunks.append(0)

    if not subchunks:
        return

    list_payload = b"INFO" + bytes(subchunks)
    list_chunk = b"LIST" + struct.pack("<I", len(list_payload)) + list_payload

    raw = bytearray(path.read_bytes())
    if len(raw) < 12 or raw[0:4] != b"RIFF":
        return
    raw.extend(list_chunk)
    new_riff_size = len(raw) - 8
    raw[4:8] = struct.pack("<I", new_riff_size)
    path.write_bytes(bytes(raw))


def _encode_syncsafe_int(value: int) -> bytes:
    """ID3v2 用 28-bit syncsafe 整数へエンコードする。"""
    return bytes(
        [
            (value >> 21) & 0x7F,
            (value >> 14) & 0x7F,
            (value >> 7) & 0x7F,
            value & 0x7F,
        ]
    )


def _build_id3v23_text_frame(frame_id: str, text: str) -> bytes:
    """ID3v2.3 UTF-16 BOM 付きテキストフレームを構築する。"""
    payload = b"\x01" + text.encode("utf-16")
    return frame_id.encode("ascii") + struct.pack(">I", len(payload)) + b"\x00\x00" + payload


def _generate_minimal_mp3(
    path: Path,
    title: str,
    artist: str,
    album: str,
    frame_count: int = 20,
) -> None:
    """有効な ID3v2.3 ヘッダ + MPEG-1 Layer III 128kbps 44.1kHz Stereo フレーム列を生成する。"""
    path.parent.mkdir(parents=True, exist_ok=True)
    frames_bytes = (
        _build_id3v23_text_frame("TIT2", title)
        + _build_id3v23_text_frame("TPE1", artist)
        + _build_id3v23_text_frame("TALB", album)
    )
    id3_header = b"ID3\x03\x00\x00" + _encode_syncsafe_int(len(frames_bytes)) + frames_bytes

    # MPEG-1 Layer III, 128 kbps, 44100 Hz, Stereo, no padding:
    # Frame size = floor(144 * 128000 / 44100) = 417 bytes
    mp3_frame_header = bytes([0xFF, 0xFB, 0x90, 0x00])
    mp3_frame = mp3_frame_header + (b"\x00" * (417 - len(mp3_frame_header)))

    path.write_bytes(id3_header + (mp3_frame * frame_count))


def _write_lrc(path: Path, lines: list[str]) -> None:
    """UTF-8 (BOM なし) で .lrc 歌詞ファイルを書き出す。"""
    path.parent.mkdir(parents=True, exist_ok=True)
    content = "\n".join(lines) + "\n"
    path.write_text(content, encoding="utf-8", newline="\n")


def _sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(65536), b""):
            h.update(chunk)
    return h.hexdigest()


def _make_writable_and_retry(func: Callable[[str], Any], path: str) -> None:
    """読み取り専用属性を解除してから削除処理を再実行する。"""
    target = Path(path)
    try:
        mode = stat.S_IREAD | stat.S_IWRITE
        if target.is_dir():
            mode |= stat.S_IEXEC
        os.chmod(path, mode)
    except OSError:
        pass
    func(path)


def _remove_tree_safely(
    target_dir: Path,
    max_attempts: int = 5,
    retry_delay_sec: float = 0.1,
) -> None:
    """Windows 環境での読み取り専用属性・一時ロックに耐性を持たせてディレクトリを削除する。"""
    if max_attempts < 1:
        raise ValueError(f"max_attempts は 1 以上で指定してください: {max_attempts}")
    if not target_dir.exists():
        return

    def _onexc(func: Callable[..., Any], path: str, exc: BaseException) -> None:
        if isinstance(exc, PermissionError):
            _make_writable_and_retry(func, path)
            return
        raise exc

    def _onerror(func: Callable[..., Any], path: str, exc_info: Any) -> None:
        exc = exc_info[1]
        if isinstance(exc, PermissionError):
            _make_writable_and_retry(func, path)
            return
        raise exc

    last_error: OSError | None = None
    for attempt in range(1, max_attempts + 1):
        try:
            if sys.version_info >= (3, 12):
                shutil.rmtree(target_dir, onexc=_onexc)
            else:
                shutil.rmtree(target_dir, onerror=_onerror)
            return
        except OSError as exc:
            last_error = exc
            if not target_dir.exists():
                return
            if attempt >= max_attempts:
                break
            time.sleep(retry_delay_sec * (2 ** (attempt - 1)))

    if last_error is not None and not isinstance(last_error, PermissionError):
        raise last_error
    raise PermissionError(
        f"ディレクトリのクリーン削除に失敗しました ({max_attempts} 回試行): {target_dir} ({last_error})"
    ) from last_error


def generate_fixtures(output_dir: Path, clean: bool = False) -> dict[str, Any]:
    """指定ディレクトリへシステムテスト用固定フィクスチャを生成する。"""
    resolved_out = output_dir.resolve()
    if clean and resolved_out.exists():
        _remove_tree_safely(resolved_out)
    resolved_out.mkdir(parents=True, exist_ok=True)

    # 1. Album_Alpha: 標準英語アルバム + 同期歌詞 (.lrc)
    alpha_dir = resolved_out / "Album_Alpha"
    _generate_sine_wav(
        alpha_dir / "01_Sine_440Hz.wav",
        frequency_hz=440.0,
        duration_sec=1.0,
        info_tags={
            "INAM": "Sine 440Hz",
            "IART": "System Test Artist",
            "IPRD": "Album Alpha",
        },
    )
    _write_lrc(
        alpha_dir / "01_Sine_440Hz.lrc",
        [
            "[ti:Sine 440Hz]",
            "[ar:System Test Artist]",
            "[al:Album Alpha]",
            "[00:00.00]First line of system test lyrics",
            "[00:00.50]Second line at 0.5 seconds",
        ],
    )
    _generate_sine_wav(
        alpha_dir / "02_Sine_880Hz.wav",
        frequency_hz=880.0,
        duration_sec=1.0,
        info_tags={
            "INAM": "Sine 880Hz",
            "IART": "System Test Artist",
            "IPRD": "Album Alpha",
        },
    )
    _generate_sine_wav(
        alpha_dir / "03_Long_Sine_660Hz_30s.wav",
        frequency_hz=660.0,
        duration_sec=30.0,
        info_tags={
            "INAM": "Long Sine 660Hz 30s",
            "IART": "System Test Artist",
            "IPRD": "Album Alpha",
        },
    )
    _write_lrc(
        alpha_dir / "03_Long_Sine_660Hz_30s.lrc",
        [
            "[ti:Long Sine 660Hz 30s]",
            "[ar:System Test Artist]",
            "[al:Album Alpha]",
            "[00:00.50]Line 1 at 0.5 seconds for seek and lyrics sync",
            "[00:02.50]Line 2 at 2.5 seconds before 3-second rule threshold",
            "[00:05.00]Line 3 at 5.0 seconds after 3-second rule threshold",
            "[00:07.50]Line 4 at 7.5 seconds during extended playback",
            "[00:15.00]Line 5 at 15.0 seconds at midpoint of track",
            "[00:25.00]Line 6 at 25.0 seconds near end of track",
        ],
    )

    # 2. Album_Beta_日本語アルバム: 日本語・記号・括弧を含むファイル名 + MP3 + 日本語 LRC
    beta_dir = resolved_out / "Album_Beta_日本語アルバム"
    jp_track_wav = beta_dir / "01_桜と風 (Live & Acoustic) [Test].wav"
    _generate_sine_wav(
        jp_track_wav,
        frequency_hz=523.25,
        duration_sec=1.0,
        info_tags={
            "INAM": "桜と風 (Live & Acoustic)",
            "IART": "テスト演奏者",
            "IPRD": "Album Beta 日本語アルバム",
        },
    )
    _write_lrc(
        beta_dir / "01_桜と風 (Live & Acoustic) [Test].lrc",
        [
            "[ti:桜と風 (Live & Acoustic)]",
            "[ar:テスト演奏者]",
            "[al:Album Beta 日本語アルバム]",
            "[00:00.00]桜舞うテストの朝",
            "[00:00.50]風が運ぶシステム検証",
        ],
    )
    _generate_minimal_mp3(
        beta_dir / "02_Minimal_Mp3_Frame.mp3",
        title="Minimal MP3 Frame",
        artist="テスト演奏者",
        album="Album Beta 日本語アルバム",
    )

    # 3. Album_EdgeCases: タグ欠損 WAV + 0 バイト破損ファイル
    edge_dir = resolved_out / "Album_EdgeCases"
    _generate_sine_wav(
        edge_dir / "no_tags_track.wav",
        frequency_hz=330.0,
        duration_sec=0.5,
        info_tags=None,
    )
    edge_dir.mkdir(parents=True, exist_ok=True)
    (edge_dir / "corrupted_zero_byte.wav").write_bytes(b"")
    (edge_dir / "corrupted_zero_byte.mp3").write_bytes(b"")

    # マニフェスト生成
    files_meta: list[dict[str, Any]] = []
    for file_path in sorted(resolved_out.rglob("*")):
        if not file_path.is_file() or file_path.name == "fixtures_manifest.json":
            continue
        rel = file_path.relative_to(resolved_out).as_posix()
        files_meta.append(
            {
                "relative_path": rel,
                "extension": file_path.suffix.lower(),
                "size_bytes": file_path.stat().st_size,
                "sha256": _sha256_file(file_path),
            }
        )

    manifest = {
        "schema_version": "1.0",
        "output_dir": str(resolved_out),
        "file_count": len(files_meta),
        "files": files_meta,
    }
    manifest_path = resolved_out / "fixtures_manifest.json"
    manifest_path.write_text(
        json.dumps(manifest, ensure_ascii=False, indent=2) + "\n",
        encoding="utf-8",
        newline="\n",
    )
    return manifest


def _parse_args(argv: list[str] | None = None) -> argparse.Namespace:
    repo_root = Path(__file__).resolve().parent.parent
    default_out = repo_root / ".agent_logs" / "system_tests" / "fixtures"
    parser = argparse.ArgumentParser(
        description="システムテスト用の固定音源・LRC フィクスチャを生成します。"
    )
    parser.add_argument(
        "--output-dir",
        type=Path,
        default=default_out,
        help="フィクスチャの出力先ディレクトリ（既定: .agent_logs/system_tests/fixtures）",
    )
    parser.add_argument(
        "--clean",
        action="store_true",
        help="生成前に既存出力ディレクトリを削除してクリーン再生成する",
    )
    parser.add_argument(
        "--json",
        action="store_true",
        dest="as_json",
        help="生成結果を JSON 形式で標準出力へ出力する",
    )
    return parser.parse_args(argv)


def main(argv: list[str] | None = None) -> int:
    args = _parse_args(argv)
    manifest = generate_fixtures(args.output_dir, clean=args.clean)
    if args.as_json:
        print(json.dumps(manifest, ensure_ascii=False, indent=2))
    else:
        print(
            f"[OK] システムテスト用フィクスチャを {manifest['file_count']} 件生成しました: "
            f"{manifest['output_dir']}"
        )
    return 0


if __name__ == "__main__":
    sys.exit(main())
