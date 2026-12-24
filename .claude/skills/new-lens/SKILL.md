---
name: new-lens
description: Create a new Huddlefield lens folder from the template and wire up its contract test.
disable-model-invocation: true
argument-hint: "[lens-id] [framework name]"
arguments: [lens_id, framework]
---

Create a new lens with id `$lens_id` based on the framework "$framework".

1. Load the `lens-authoring` skill and follow it exactly.
2. Ask me for anything you cannot infer: the codes and their definitions, the consent scope,
   and whether the lens needs timestamps. Do not invent a framework's codes; if unsure, ask.
3. Create `lenses/$lens_id/` with lens.json, prompt.md, schema.json and one synthetic fixture
   set (transcript, expected, recorded).
4. Add or extend the lens contract test in `tests/` so it loads the folder, validates the schema,
   and checks the recorded response against expected labels.
5. Run `dotnet build -warnaserror` and `dotnet test`. Report results.
6. Add one line for the lens to docs/lenses.md.
7. Propose a commit message and wait for my approval.
