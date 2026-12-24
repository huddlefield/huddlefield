import pytest
from support import REPO_MODELS, stub_command

from huddlefield_assistant.__main__ import main, server_command
from huddlefield_assistant.options import API_KEY_VARIABLE
from huddlefield_assistant.policy import SERVER_TOOLS


def test_check_only_passes_without_a_key_or_model(monkeypatch, capsys):
    monkeypatch.delenv(API_KEY_VARIABLE, raising=False)
    code = main(["--team", "tryout", "--check-only", "--huddlefield", stub_command("--tools", ",".join(SERVER_TOOLS))])
    assert code == 0
    assert "exactly the expected tools" in capsys.readouterr().err


def test_check_only_fails_on_an_extra_tool(capsys):
    tools = ",".join([*SERVER_TOOLS, "run_lens"])
    code = main(["--team", "tryout", "--check-only", "--huddlefield", stub_command("--tools", tools)])
    assert code == 2


def test_question_without_key_stops_before_the_server_or_model(monkeypatch, capsys):
    monkeypatch.delenv(API_KEY_VARIABLE, raising=False)
    code = main(["--team", "tryout", "--models", REPO_MODELS, "--huddlefield", stub_command("--exit"), "How was P3?"])
    assert code == 2
    assert API_KEY_VARIABLE in capsys.readouterr().err


def test_unknown_model_name_stops(monkeypatch, capsys):
    monkeypatch.setenv(API_KEY_VARIABLE, "test-key")
    code = main(["--team", "tryout", "--models", REPO_MODELS, "--model", "nope", "Q?"])
    assert code == 2


@pytest.mark.parametrize("quote", ['"', "'"])
def test_huddlefield_command_drops_quotes_around_a_part(quote):
    q = quote
    server = server_command(f"{q}C:/Program Files/dotnet/dotnet.exe{q} run --project {q}src/Huddlefield.Cli{q} --")
    assert server.command == "C:/Program Files/dotnet/dotnet.exe"
    assert server.prefix == ("run", "--project", "src/Huddlefield.Cli", "--")


@pytest.mark.parametrize("command", ["", '"dotnet run'])
def test_unusable_huddlefield_command_is_a_setup_error(command, capsys):
    assert main(["--team", "tryout", "--check-only", "--huddlefield", command]) == 2
    assert "--huddlefield" in capsys.readouterr().err
