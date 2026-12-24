"""scripts/build_dist.py refuses archives that hold anything but our files, and bad versions (ADR 0016)."""

import importlib.util
import zipfile
from pathlib import Path

import pytest

SCRIPT = Path(__file__).resolve().parents[1] / "scripts" / "build_dist.py"
_spec = importlib.util.spec_from_file_location("build_dist", SCRIPT)
build_dist = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(build_dist)

GOOD = {
    "huddlefield_assistant/__init__.py": b"",
    "huddlefield_assistant/models.json": b"{}",
    "huddlefield_assistant-1.2.3.dist-info/licenses/THIRD-PARTY-NOTICES.md": b"notices",
    "huddlefield_assistant-1.2.3.dist-info/licenses/LICENSE": b"license",
    "huddlefield_assistant-1.2.3.dist-info/licenses/NOTICE": b"notice",
    "huddlefield_assistant-1.2.3.dist-info/METADATA": b"",
    "huddlefield_assistant-1.2.3.dist-info/RECORD": b"",
}


def wheel(tmp_path: Path, extra: dict[str, bytes]) -> Path:
    path = tmp_path / "huddlefield_assistant-1.2.3-py3-none-any.whl"
    with zipfile.ZipFile(path, "w") as archive:
        for name, data in {**GOOD, **extra}.items():
            archive.writestr(name, data)
    return path


def test_our_files_pass(tmp_path):
    build_dist.check(wheel(tmp_path, {}))


@pytest.mark.parametrize(
    "extra",
    [
        {"claude_agent_sdk/_bundled/claude.exe": b"x"},
        {"huddlefield_assistant/claude": b"x"},
        {"huddlefield_assistant/helper.dll": b"x"},
        {"huddlefield_assistant/big.json": b"x" * (build_dist.MAX_BYTES + 1)},
    ],
)
def test_other_files_fail(tmp_path, extra):
    with pytest.raises(SystemExit):
        build_dist.check(wheel(tmp_path, extra))


@pytest.mark.parametrize("missing", ["models.json", "/LICENSE", "/NOTICE", "THIRD-PARTY-NOTICES.md"])
def test_missing_required_file_fails(tmp_path, missing):
    path = tmp_path / "huddlefield_assistant-1.2.3-py3-none-any.whl"
    with zipfile.ZipFile(path, "w") as archive:
        for name, data in GOOD.items():
            if not name.endswith(missing):
                archive.writestr(name, data)
    with pytest.raises(SystemExit, match="lacks"):
        build_dist.check(path)


@pytest.mark.parametrize("version", ["1.2", "1.2.3-rc1", "01.2.3", "v1.2.3"])
def test_bad_version_fails(tmp_path, version):
    pyproject = tmp_path / "pyproject.toml"
    pyproject.write_text('version = "0.0.0.dev0"\n', encoding="utf-8")
    with pytest.raises(SystemExit):
        build_dist.set_version(pyproject, version)


def test_version_is_set(tmp_path):
    pyproject = tmp_path / "pyproject.toml"
    pyproject.write_text('name = "x"\nversion = "0.0.0.dev0"\n', encoding="utf-8")
    build_dist.set_version(pyproject, "1.2.3")
    assert 'version = "1.2.3"' in pyproject.read_text(encoding="utf-8")
