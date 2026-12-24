# Third-party notices (huddlefield-assistant)

This package contains only Huddlefield's own code and a copy of Huddlefield's `lenses/models.json`. It contains no
third-party code: pip downloads and installs its dependencies from PyPI, each under its own license.

| Dependency | Version | License |
|---|---|---|
| claude-agent-sdk | 0.2.182 | MIT. Its wheel bundles the Claude Code executable, which is under Anthropic's own terms (https://www.anthropic.com/legal), not MIT |
| mcp | 2.3.0 | MIT |

Their own dependencies (installed by pip) are under MIT, BSD, Apache-2.0, PSF or, for `certifi`, MPL-2.0 licenses.

The assistant uses the Claude API with an API key (`HUDDLEFIELD_ANTHROPIC_API_KEY`), as Anthropic's terms require for
products built on the Agent SDK. Huddlefield is not affiliated with Anthropic.
