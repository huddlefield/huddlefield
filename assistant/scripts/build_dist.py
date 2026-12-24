"""Builds the assistant's wheel and sdist (M8 Step 3, ADR 0016) and checks what they hold.

`python assistant/scripts/build_dist.py --out <dir> [--version X.Y.Z] [--smoke]` (free, no model call).

The build runs on a temp copy of `assistant/`, so the tree stays clean: the copy gets `lenses/models.json` (the only
source of model ids) as package data, the root's `LICENSE` and `NOTICE`, and, with `--version`, the release's version in
place of the committed `0.0.0.dev0`. Each archive must hold the models file, the license and the notices, and nothing
from the Agent SDK's bundled Claude Code binary: pip fetches that for the coach, we never redistribute it. `--smoke`
installs the wheel without its dependencies into a fresh venv and resolves the default model from the installed copy,
outside the repo.
"""

import argparse
import re
import shutil
import subprocess
import sys
import tarfile
import tempfile
import venv
import zipfile
from pathlib import Path

from packaging.version import InvalidVersion, Version

ASSISTANT = Path(__file__).resolve().parents[1]
MODELS = ASSISTANT.parent / "lenses" / "models.json"
LICENSE_FILES = ("LICENSE", "NOTICE")
FORBIDDEN = re.compile(r"(^|/)(_bundled|claude(\.exe)?)(/|$)", re.IGNORECASE)
# Only our source, data and packaging metadata may be packed; anything else (a binary, an archive) is refused.
ALLOWED_SUFFIXES = {".py", ".json", ".md", ".toml", ".txt", ".cfg"}
ALLOWED_BARE = {"METADATA", "WHEEL", "RECORD", "PKG-INFO", *LICENSE_FILES}
MAX_BYTES = 1_000_000


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--out", type=Path, required=True, help="folder for the wheel and sdist")
    parser.add_argument("--version", help="the release's version (X.Y.Z); default: the committed dev version")
    parser.add_argument("--smoke", action="store_true", help="install the wheel in a fresh venv and resolve a model")
    return parser.parse_args()


def set_version(pyproject: Path, version: str) -> None:
    if not re.fullmatch(r"(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)", version):
        raise SystemExit(f"--version must look like 1.2.3, not '{version}'.")
    text = pyproject.read_text(encoding="utf-8")
    text, count = re.subn(r'(?m)^version = "0\.0\.0\.dev0"$', f'version = "{version}"', text)
    if count != 1:
        raise SystemExit('pyproject.toml must hold exactly one version = "0.0.0.dev0".')
    pyproject.write_text(text, encoding="utf-8")


def add_license_files(source: Path) -> None:
    """Copies the root's license files in and declares them; the committed file lists only what assistant/ holds."""
    pyproject = source / "pyproject.toml"
    text = pyproject.read_text(encoding="utf-8")
    committed = 'license-files = ["THIRD-PARTY-NOTICES.md"]'
    if text.count(committed) != 1:
        raise SystemExit(f"pyproject.toml must hold exactly one {committed}.")
    added = "".join(f'"{name}", ' for name in LICENSE_FILES)
    pyproject.write_text(text.replace(committed, committed.replace("[", f"[{added}")), encoding="utf-8")
    for name in LICENSE_FILES:
        shutil.copy2(ASSISTANT.parent / name, source / name)


def files_in(archive: Path) -> dict[str, int]:
    """Each file's name and size (directories left out)."""
    if archive.suffix == ".whl":
        with zipfile.ZipFile(archive) as wheel:
            return {info.filename: info.file_size for info in wheel.infolist() if not info.is_dir()}
    with tarfile.open(archive) as sdist:
        return {member.name: member.size for member in sdist.getmembers() if not member.isdir()}


def check(archive: Path) -> None:
    files = files_in(archive)
    for required in ("huddlefield_assistant/models.json", "THIRD-PARTY-NOTICES.md", *LICENSE_FILES):
        if not any(f"/{name}".endswith(f"/{required}") for name in files):
            raise SystemExit(f"{archive.name} lacks {required}.")
    for name, size in files.items():
        if FORBIDDEN.search(name):
            raise SystemExit(f"{archive.name} holds {name}; the Claude Code binary must never be packed.")
        path = Path(name)
        if path.suffix.lower() not in ALLOWED_SUFFIXES and path.name not in ALLOWED_BARE:
            raise SystemExit(f"{archive.name} holds {name}; only source, data and metadata files may be packed.")
        if size > MAX_BYTES:
            raise SystemExit(f"{archive.name} holds {name} ({size} bytes); no packed file may exceed {MAX_BYTES}.")


def smoke(wheel: Path, work: Path) -> None:
    env = work / "venv"
    venv.create(env, with_pip=True)
    python = env / ("Scripts/python.exe" if sys.platform == "win32" else "bin/python")
    # No dependencies: the check needs only the package itself, and the SDK's wheel is large.
    subprocess.run([python, "-m", "pip", "install", "-q", "--no-deps", wheel], check=True)
    script = env / ("Scripts/huddlefield-assistant.exe" if sys.platform == "win32" else "bin/huddlefield-assistant")
    if not script.is_file():
        raise SystemExit("The wheel installs no huddlefield-assistant command.")
    code = (
        "from huddlefield_assistant.models import default_models_file, resolve_model\n"
        "path = default_models_file()\n"
        "assert 'site-packages' in path.parts, path\n"
        "print(resolve_model('sonnet', path))\n"
    )
    # -I: isolated, so neither the repo nor the current folder is on the path; cwd outside the repo.
    subprocess.run([python, "-I", "-c", code], check=True, cwd=work)


def main() -> int:
    args = parse_args()
    out = args.out.resolve()
    out.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="huddlefield-assistant-") as temp:
        work = Path(temp)
        source = work / "assistant"
        shutil.copytree(ASSISTANT / "src", source / "src", ignore=shutil.ignore_patterns("__pycache__", "*.egg-info"))
        for name in ("pyproject.toml", "README.md", "THIRD-PARTY-NOTICES.md"):
            shutil.copy2(ASSISTANT / name, source / name)
        add_license_files(source)
        shutil.copy2(MODELS, source / "src" / "huddlefield_assistant" / "models.json")
        if args.version:
            set_version(source / "pyproject.toml", args.version)

        dist = work / "dist"
        subprocess.run([sys.executable, "-m", "build", "--outdir", dist, source], check=True)
        built = sorted(dist.iterdir())
        wheels = [path for path in built if path.suffix == ".whl"]
        if len(wheels) != 1 or len(built) != 2:
            raise SystemExit(f"Expected one wheel and one sdist, got {[path.name for path in built]}.")
        for archive in built:
            check(archive)
        try:
            version = Version(wheels[0].name.split("-")[1])
        except InvalidVersion as error:
            raise SystemExit(f"The wheel's version can't be read: {wheels[0].name}.") from error
        if args.version and str(version) != args.version:
            raise SystemExit(f"Built version {version}, expected {args.version}.")
        if args.smoke:
            smoke(wheels[0], work)
        for archive in built:
            shutil.copy2(archive, out / archive.name)
            print(f"Built {out / archive.name}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
