# Security policy

## Report a vulnerability

Report it privately: on this repository's **Security** tab, choose **Report a vulnerability**. Please don't open a
public issue, pull request or discussion for it. One maintainer reads the reports, so an answer may take some days.

**Never include real conversations.** Use synthetic data only: no real transcript, report, name, pseudonym map or
store file (`.huddlefield/`), and no API key. Reproduce the problem with invented people.

Helpful to include: the version (`huddlefield --version`) or commit, your operating system, the steps, and what an
attacker or a mistake could reach.

## What matters most here

Huddlefield handles conversations between real people, so a privacy failure is a vulnerability. For example:

- a name, the pseudonym map or unredacted text reaching a model, a log or the MCP server;
- an analysis, a trend or an MCP answer about someone without their consent in scope, or after they withdrew it;
- text in a transcript that makes the tool or the assistant do more than analyze it;
- a way to run code, read other files or change the store through a transcript, a lens file or the MCP server;
- a workflow in this repository that lets a pull request's code, or a fork, do more than read the repository.

A wrong or weak finding by a lens is not a vulnerability; open an issue for it, with a synthetic example.

## Supported versions

Fixes go into `main` and the next release. Only the newest release is supported.
