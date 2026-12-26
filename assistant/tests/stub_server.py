"""A stand-in for `huddlefield mcp` over stdio: offers the tools named on the command line, nothing else.

Usage: python stub_server.py [--tools a,b,c] [--exit] [--expect "mcp --team T --db P"] [--no-key] [--people TEXT]
       mcp --team T [--db P]
`--exit` quits before speaking the protocol, to test an unreachable server. `--expect` quits the same way unless
the arguments from `mcp` on are exactly the given ones. `--no-key` quits the same way if an API key reached it.
Called as `people list` instead of `mcp`, it prints `--people` (`_` for a space, `/` for a line break) as UTF-8.
"""

import os
import sys

from mcp.server.mcpserver import MCPServer


def main(argv: list[str]) -> None:
    if "--exit" in argv:
        sys.exit(3)
    if "--expect" in argv:
        expected = argv[argv.index("--expect") + 1].split(" ")
        if argv[argv.index("mcp") :] != expected:
            sys.exit(3)
    if "--no-key" in argv and (os.environ.get("HUDDLEFIELD_ANTHROPIC_API_KEY") or os.environ.get("ANTHROPIC_API_KEY")):
        sys.exit(3)
    if "people" in argv and "list" in argv:
        if "--people" not in argv:
            sys.exit(3)
        text = argv[argv.index("--people") + 1].replace("_", " ").replace("/", "\n")
        sys.stdout.buffer.write(text.encode("utf-8"))
        return
    tools = argv[argv.index("--tools") + 1].split(",") if "--tools" in argv else []
    server = MCPServer("huddlefield")
    for name in filter(None, tools):
        server.add_tool(lambda: "{}", name=name, description="stub")
    server.run("stdio")


if __name__ == "__main__":
    main(sys.argv[1:])
