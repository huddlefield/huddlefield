---
name: scaffold-solution
description: Create the Huddlefield .NET solution, projects, references and test projects for milestone 1. Run once on an empty repo.
disable-model-invocation: true
---

# Scaffold the Huddlefield solution (milestone 1)

Run from the repo root in PowerShell 7. Stop and report if any step fails; do not improvise
alternative project names or layouts. Explain each command group briefly before running it.

## 1. Check prerequisites
- `dotnet --list-sdks` must show a 10.0.x SDK. If not, stop and tell the user to run `scripts/setup-dev.ps1`.
- `global.json`, `Directory.Build.props`, `Directory.Packages.props` and `.editorconfig` already exist at the root. Do not overwrite them.

## 2. Create the solution and projects
```powershell
dotnet new sln -n Huddlefield
dotnet new classlib -n Huddlefield.Core    -o src/Huddlefield.Core
dotnet new classlib -n Huddlefield.Ingest  -o src/Huddlefield.Ingest
dotnet new classlib -n Huddlefield.Privacy -o src/Huddlefield.Privacy
dotnet new classlib -n Huddlefield.Llm     -o src/Huddlefield.Llm
dotnet new console  -n Huddlefield.Cli     -o src/Huddlefield.Cli
dotnet new xunit    -n Huddlefield.Core.Tests   -o tests/Huddlefield.Core.Tests
dotnet new xunit    -n Huddlefield.Ingest.Tests -o tests/Huddlefield.Ingest.Tests
```
Delete the template files `Class1.cs` in each class library.

## 3. Add projects to the solution
```powershell
Get-ChildItem -Recurse -Filter *.csproj src, tests | ForEach-Object { dotnet sln add $_.FullName }
```

## 4. Project references (direction matters: everything points toward Core)
```powershell
dotnet add src/Huddlefield.Ingest  reference src/Huddlefield.Core
dotnet add src/Huddlefield.Privacy reference src/Huddlefield.Core
dotnet add src/Huddlefield.Llm     reference src/Huddlefield.Core
dotnet add src/Huddlefield.Cli     reference src/Huddlefield.Core src/Huddlefield.Ingest src/Huddlefield.Privacy src/Huddlefield.Llm
dotnet add tests/Huddlefield.Core.Tests   reference src/Huddlefield.Core
dotnet add tests/Huddlefield.Ingest.Tests reference src/Huddlefield.Ingest src/Huddlefield.Core
```
Core must reference nothing. Never add an Anthropic package outside Huddlefield.Llm.

## 5. Central package management
Template projects may contain `Version=` attributes on PackageReference items. Move each version
into `Directory.Packages.props` as a `PackageVersion` entry and remove the attribute from the csproj.

## 6. Verify
```powershell
dotnet build -warnaserror
dotnet test
dotnet format --verify-no-changes
```
All three must pass. Report the output summary, then propose a commit
("M1: scaffold solution") and wait for approval before committing.
