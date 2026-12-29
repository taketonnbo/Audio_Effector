#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""tools/format_coverage_summary.py の単体テスト。"""

from __future__ import annotations

import io
import sys
import tempfile
import unittest
from contextlib import redirect_stderr, redirect_stdout
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parent.parent.parent
sys.path.insert(0, str(REPO_ROOT / "tools"))

import format_coverage_summary as sut  # noqa: E402


class FormatCoverageSummaryTests(unittest.TestCase):
    """Cobertura XML 集計および Markdown Summary 生成の単体テスト。"""

    def test_異なるsource基準の複数XMLが重複カウントされず正確にマージされること(self) -> None:
        # Arrange
        xml_domain = """<?xml version="1.0" encoding="utf-8"?>
<coverage line-rate="0.5" branch-rate="0.5">
  <sources>
    <source>C:/repo/AudioEffector.Domain/</source>
  </sources>
  <packages>
    <package name="AudioEffector.Domain">
      <classes>
        <class name="AudioEffector.Domain.ValueObjects.AlbumId" filename="ValueObjects/AlbumId.cs">
          <lines>
            <line number="10" hits="2" branch="False" />
            <line number="11" hits="0" branch="True" condition-coverage="50% (1/2)" />
          </lines>
        </class>
      </classes>
    </package>
  </packages>
</coverage>
"""
        xml_application = """<?xml version="1.0" encoding="utf-8"?>
<coverage line-rate="1.0" branch-rate="1.0">
  <sources>
    <source>C:/repo/</source>
  </sources>
  <packages>
    <package name="AudioEffector.Domain">
      <classes>
        <class name="AudioEffector.Domain.ValueObjects.AlbumId" filename="AudioEffector.Domain/ValueObjects/AlbumId.cs">
          <lines>
            <line number="10" hits="0" branch="False" />
            <line number="11" hits="3" branch="True" condition-coverage="100% (2/2)" />
          </lines>
        </class>
      </classes>
    </package>
    <package name="AudioEffector.Application">
      <classes>
        <class name="AudioEffector.Application.UseCases.PlayTrackUseCase" filename="AudioEffector.Application/UseCases/PlayTrackUseCase.cs">
          <lines>
            <line number="20" hits="5" branch="False" />
            <line number="21" hits="0" branch="False" />
          </lines>
        </class>
      </classes>
    </package>
  </packages>
</coverage>
"""
        with tempfile.TemporaryDirectory() as tmp:
            p1 = Path(tmp) / "run1" / "coverage.cobertura.xml"
            p2 = Path(tmp) / "run2" / "coverage.cobertura.xml"
            p1.parent.mkdir(parents=True, exist_ok=True)
            p2.parent.mkdir(parents=True, exist_ok=True)
            p1.write_text(xml_domain, encoding="utf-8")
            p2.write_text(xml_application, encoding="utf-8")

            # Act
            summary = sut.aggregate_cobertura_files([p1, p2])

        # Assert
        by_name = {p.project: p for p in summary.projects}
        self.assertEqual(summary.source_file_count, 2)
        self.assertEqual(len(summary.projects), 5)

        domain = by_name["AudioEffector.Domain"]
        self.assertEqual(domain.lines_valid, 2)
        self.assertEqual(domain.lines_covered, 2)
        self.assertEqual(domain.branches_valid, 2)
        self.assertEqual(domain.branches_covered, 2)

        app = by_name["AudioEffector.Application"]
        self.assertEqual(app.lines_valid, 2)
        self.assertEqual(app.lines_covered, 1)
        self.assertEqual(app.branches_valid, 0)
        self.assertEqual(app.branches_covered, 0)
        self.assertIsNone(app.branch_rate)

        self.assertEqual(summary.total.lines_valid, 4)
        self.assertEqual(summary.total.lines_covered, 3)
        self.assertEqual(summary.total.branches_valid, 2)
        self.assertEqual(summary.total.branches_covered, 2)

    def test_テストプロジェクトと自動生成コードが除外されValueObjectsは保持されること(self) -> None:
        # Arrange
        xml_content = """<?xml version="1.0" encoding="utf-8"?>
<coverage>
  <sources>
    <source>C:/repo/</source>
  </sources>
  <packages>
    <package name="AudioEffector">
      <classes>
        <class name="AudioEffector.MainWindow" filename="AudioEffector/MainWindow.xaml.cs">
          <lines>
            <line number="10" hits="1" branch="False" />
          </lines>
        </class>
        <class name="AudioEffector.MainWindowGenerated" filename="AudioEffector/obj/Debug/net10.0-windows/MainWindow.g.cs">
          <lines>
            <line number="1" hits="0" branch="False" />
            <line number="2" hits="0" branch="False" />
          </lines>
        </class>
        <class name="AudioEffector.Resources" filename="AudioEffector/Properties/Resources.Designer.cs">
          <lines>
            <line number="5" hits="0" branch="False" />
          </lines>
        </class>
        <class name="AudioEffector.TempGen" filename="AudioEffector/TemporaryGeneratedFile_1234.cs">
          <lines>
            <line number="1" hits="0" branch="False" />
          </lines>
        </class>
      </classes>
    </package>
    <package name="AudioEffector.Domain">
      <classes>
        <class name="AudioEffector.Domain.ValueObjects.TrackId" filename="AudioEffector.Domain/ValueObjects/TrackId.cs">
          <lines>
            <line number="12" hits="4" branch="False" />
          </lines>
        </class>
      </classes>
    </package>
    <package name="AudioEffector.Tests">
      <classes>
        <class name="AudioEffector.Tests.DummyTest" filename="AudioEffector.Tests/DummyTest.cs">
          <lines>
            <line number="1" hits="10" branch="False" />
          </lines>
        </class>
      </classes>
    </package>
  </packages>
</coverage>
"""
        with tempfile.TemporaryDirectory() as tmp:
            xml_path = Path(tmp) / "coverage.cobertura.xml"
            xml_path.write_text(xml_content, encoding="utf-8")

            # Act
            summary = sut.aggregate_cobertura_files([xml_path])

        # Assert
        by_name = {p.project: p for p in summary.projects}
        self.assertEqual(by_name["AudioEffector"].lines_valid, 1)
        self.assertEqual(by_name["AudioEffector"].lines_covered, 1)
        self.assertEqual(by_name["AudioEffector.Domain"].lines_valid, 1)
        self.assertEqual(by_name["AudioEffector.Domain"].lines_covered, 1)
        self.assertEqual(summary.total.lines_valid, 2)
        self.assertEqual(summary.total.lines_covered, 2)

    def test_is_generated_source_fileが各種生成ファイルと通常ソースを正しく判別すること(self) -> None:
        # Arrange / Act / Assert
        self.assertTrue(sut.is_generated_source_file("c:/repo/audioeffector/obj/debug/app.g.cs"))
        self.assertTrue(sut.is_generated_source_file("c:/repo/audioeffector/bin/debug/foo.cs"))
        self.assertTrue(sut.is_generated_source_file("c:/repo/audioeffector/MainWindow.g.i.cs"))
        self.assertTrue(sut.is_generated_source_file("c:/repo/audioeffector/Resources.Designer.cs"))
        self.assertTrue(sut.is_generated_source_file("c:/repo/audioeffector/TemporaryGeneratedFile_abc.cs"))
        self.assertTrue(sut.is_generated_source_file("c:/repo/audioeffector/.NETCoreApp,Version=v10.0.AssemblyAttributes.cs"))

        self.assertFalse(sut.is_generated_source_file("c:/repo/audioeffector.domain/valueobjects/albumid.cs"))
        self.assertFalse(sut.is_generated_source_file("c:/repo/audioeffector/viewmodels/mainwindowviewmodel.cs"))
        self.assertFalse(sut.is_generated_source_file("c:/repo/audioeffector/services/objectpool.cs"))

    def test_Markdownサマリーに全5プロジェクトと合計行とArtifact案内が出力されること(self) -> None:
        # Arrange
        summary = sut.CoverageSummary(
            source_file_count=5,
            projects=(
                sut.ProjectCoverage("AudioEffector", 50, 100, 10, 20),
                sut.ProjectCoverage("AudioEffector.Application", 80, 100, 15, 20),
                sut.ProjectCoverage("AudioEffector.Domain", 90, 100, 18, 20),
                sut.ProjectCoverage("AudioEffector.Infrastructure", 60, 100, 12, 20),
                sut.ProjectCoverage("AudioEffector.McpServer", 0, 0, 0, 0),
            ),
            total=sut.ProjectCoverage("Total", 280, 400, 55, 80),
        )

        # Act
        md = sut.format_markdown_summary(summary)

        # Assert
        self.assertIn("## テストカバレッジレポート", md)
        self.assertIn("`AudioEffector` | 50.0% | 50 / 100 | 50.0% | 10 / 20", md)
        self.assertIn("`AudioEffector.McpServer` | N/A | 0 / 0 | N/A | 0 / 0", md)
        self.assertIn("| **合計 (Total)** | **70.0%** | **280 / 400** | **68.8%** | **55 / 80** |", md)
        self.assertIn("coverage-report", md)
        self.assertIn("レポート出力専用", md)

    def test_CLIがカバレッジ0パーセントでもexit0でサマリーファイルへ追記すること(self) -> None:
        # Arrange
        xml_content = """<?xml version="1.0" encoding="utf-8"?>
<coverage>
  <sources><source>C:/repo/</source></sources>
  <packages>
    <package name="AudioEffector.Domain">
      <classes>
        <class name="C" filename="AudioEffector.Domain/Sample.cs">
          <lines>
            <line number="1" hits="0" branch="True" condition-coverage="0% (0/2)" />
          </lines>
        </class>
      </classes>
    </package>
  </packages>
</coverage>
"""
        with tempfile.TemporaryDirectory() as tmp:
            cov_dir = Path(tmp) / "cov" / "guid-1"
            cov_dir.mkdir(parents=True, exist_ok=True)
            (cov_dir / "coverage.cobertura.xml").write_text(xml_content, encoding="utf-8")

            summary_file = Path(tmp) / "summary.md"
            summary_file.write_text("# Existing\n\n", encoding="utf-8")

            stdout_buf = io.StringIO()
            stderr_buf = io.StringIO()

            # Act
            with redirect_stdout(stdout_buf), redirect_stderr(stderr_buf):
                exit_code = sut.main(
                    [
                        "--coverage-dir",
                        str(Path(tmp) / "cov"),
                        "--summary-file",
                        str(summary_file),
                    ]
                )

            written = summary_file.read_text(encoding="utf-8")

        # Assert
        self.assertEqual(exit_code, 0)
        self.assertEqual(stderr_buf.getvalue(), "")
        self.assertTrue(written.startswith("# Existing\n\n"))
        self.assertIn("`AudioEffector.Domain` | 0.0% | 0 / 1 | 0.0% | 0 / 2", written)

    def test_CLIがXML未検出時にエラー終了すること(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            stderr_buf = io.StringIO()

            # Act
            with redirect_stderr(stderr_buf):
                exit_code = sut.main(["--coverage-dir", tmp])

        # Assert
        self.assertEqual(exit_code, 1)
        self.assertIn("ERROR", stderr_buf.getvalue())

    def test_CLIが不正なXML形式時にエラー終了すること(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            bad_xml = Path(tmp) / "coverage.cobertura.xml"
            bad_xml.write_text("<not-coverage></not-coverage>", encoding="utf-8")
            stderr_buf = io.StringIO()

            # Act
            with redirect_stderr(stderr_buf):
                exit_code = sut.main(["--files", str(bad_xml)])

        # Assert
        self.assertEqual(exit_code, 1)
        self.assertIn("ERROR", stderr_buf.getvalue())


if __name__ == "__main__":
    unittest.main()
