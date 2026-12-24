import json
from pathlib import Path

import pytest

from huddlefield_assistant import models
from huddlefield_assistant.models import ModelError, default_models_file, resolve_model

REPO_MODELS = Path(__file__).resolve().parents[2] / "lenses" / "models.json"
PACKAGE = Path(__file__).resolve().parents[1] / "src" / "huddlefield_assistant"


def test_default_name_resolves_from_the_repo_models_file():
    assert resolve_model("sonnet", REPO_MODELS).startswith("claude-")


def test_default_file_in_a_checkout_is_the_repo_file():
    # The packaged copy exists only inside a built wheel (scripts/build_dist.py), never in the source tree.
    assert not (PACKAGE / "models.json").exists()
    assert default_models_file() == REPO_MODELS


def test_default_file_prefers_the_packaged_copy(tmp_path, monkeypatch):
    package = tmp_path / "site-packages" / "huddlefield_assistant"
    package.mkdir(parents=True)
    (package / "models.json").write_text(REPO_MODELS.read_text(encoding="utf-8"), encoding="utf-8")
    monkeypatch.setattr(models, "__file__", str(package / "models.py"))
    assert default_models_file() == package / "models.json"
    assert resolve_model("sonnet", default_models_file()).startswith("claude-")


def test_unknown_name_is_an_error():
    with pytest.raises(ModelError):
        resolve_model("gpt", REPO_MODELS)


@pytest.mark.parametrize("content", ["", "{}", '{"models": 3}', "not json"])
def test_unreadable_file_is_an_error(tmp_path, content):
    path = tmp_path / "models.json"
    path.write_text(content, encoding="utf-8")
    with pytest.raises(ModelError):
        resolve_model("sonnet", path)


def test_missing_file_is_an_error(tmp_path):
    with pytest.raises(ModelError):
        resolve_model("sonnet", tmp_path / "none.json")


def test_entry_without_string_id_is_skipped(tmp_path):
    path = tmp_path / "models.json"
    path.write_text(json.dumps({"models": [{"name": "sonnet", "id": 5}]}), encoding="utf-8")
    with pytest.raises(ModelError):
        resolve_model("sonnet", path)


def test_no_model_id_in_the_package_source():
    for source in PACKAGE.glob("*.py"):
        assert "claude-" not in source.read_text(encoding="utf-8"), source.name
