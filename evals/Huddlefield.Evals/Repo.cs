using Huddlefield.Core;
using Huddlefield.Llm;

namespace Huddlefield.Evals;

/// <summary>
/// What an eval reads from the repository: the model catalog, every lens, the playbook, the selection call, the judge and the cases,
/// all through the production loaders. The root is the first folder up from the working or the build directory that
/// holds <c>Huddlefield.slnx</c>.
/// </summary>
internal sealed record Repo(
    string Root,
    ModelCatalog Models,
    IReadOnlyList<PlaybookEntry> Entries,
    SelectionDefinition Selection,
    string ModelName,
    JudgeDefinition Judge,
    string JudgeModelName,
    IReadOnlyList<(EvalCase Case, SelectionInput Input)> Cases)
{
    public string SelectionEvalFolder => Path.Combine(Root, "evals", "selection");

    public string JudgeFolder => Path.Combine(SelectionEvalFolder, JudgeDefinition.FolderName);

    public static Repo Load()
    {
        var root = FindRoot();
        var lensesRoot = Path.Combine(root, "lenses");
        var models = ModelCatalog.Load(lensesRoot);
        var (lenses, skipped) = LensLoader.LoadAll(models, lensesRoot);
        if (skipped.Count > 0)
        {
            // An eval runs on every shipped lens, so a broken one stops it.
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(skipped[0].Error);
        }
        var playbook = Path.Combine(root, "playbook");
        var entries = PlaybookLoader.Load(playbook, lenses);
        var selection = SelectionLoader.Load(models, Path.Combine(playbook, SelectionLoader.FolderName));
        var modelName = models.Models.First(m => m.Id == selection.Model).Name;
        var evalFolder = Path.Combine(root, "evals", "selection");
        var judge = JudgeDefinition.Load(models, Path.Combine(evalFolder, JudgeDefinition.FolderName));
        var judgeModelName = models.Models.First(m => m.Id == judge.Model).Name;
        return new Repo(root, models, entries, selection, modelName, judge, judgeModelName, CaseSet.Load(evalFolder, entries));
    }

    /// <summary>The repository root, without loading anything from it.</summary>
    public static string FindRoot() => FindRoot(Directory.GetCurrentDirectory()) ?? FindRoot(AppContext.BaseDirectory)
        ?? throw new InvalidOperationException("Run from inside the Huddlefield repository (no Huddlefield.slnx found).");

    private static string? FindRoot(string start)
    {
        for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Huddlefield.slnx")))
            {
                return dir.FullName;
            }
        }

        return null;
    }
}
