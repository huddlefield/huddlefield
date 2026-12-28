using System.CommandLine;
using System.Text;
using Huddlefield.Cli;
using Huddlefield.Llm;
using Huddlefield.Reports;
using Huddlefield.Store;

// The report uses non-ASCII characters (·, —); the Windows console defaults to a legacy code page.
Console.OutputEncoding = Encoding.UTF8;

// One --db for every command: the local store (ADR 0006).
var databaseOption = new Option<string>("--db")
{
    Description = "Local store file.",
    HelpName = "path",
    Recursive = true,
    DefaultValueFactory = _ => StorePaths.Default,
};

var fileArgument = new Argument<FileInfo>("file") { Description = "Transcript to analyze (.vtt)." };
var teamOption = new Option<string>("--team")
{
    Description = "The team's workspace: speakers are linked to its people and their consent is checked before analysis.",
    Required = true,
};
var lensOption = new Option<string[]>("--lens")
{
    Description = "Lens to run (repeat for several), e.g. action-modes. Calls Claude with your HUDDLEFIELD_ANTHROPIC_API_KEY.",
};

var modelOption = new Option<string?>("--model")
{
    Description = "Run every lens on this model from lenses/models.json (haiku, sonnet, opus). Defaults to each lens's model_tier.",
    HelpName = "name",
};

var heldOnOption = new Option<string?>("--date") { Description = "When the meeting took place (yyyy-mm-dd). Defaults to today." };
var suggestOption = new Option<bool>("--suggest")
{
    Description = "For up to two matched playbook entries, ask Claude which remedies fit (HUDDLEFIELD_ANTHROPIC_API_KEY; only when an entry matches).",
};
var analyze = new Command("analyze", "Analyze a transcript, print a Markdown report and store its results in the team's workspace. " + MarkdownReport.IntendedUse)
{
    fileArgument,
    teamOption,
    lensOption,
    modelOption,
    heldOnOption,
    suggestOption,
};
// One process runs one command, so one set of runners (one model client) serves the whole analysis.
var runners = new ModelRunners();
analyze.SetAction((parseResult, cancellationToken) => AnalyzeCommand.RunAsync(
    new AnalyzeRequest(
        parseResult.GetValue(fileArgument)!,
        parseResult.GetValue(teamOption)!,
        parseResult.GetValue(lensOption) ?? [],
        Path.Combine(AppContext.BaseDirectory, "lenses"),
        parseResult.GetValue(databaseOption)!,
        parseResult.GetValue(heldOnOption),
        parseResult.GetValue(modelOption),
        Path.Combine(AppContext.BaseDirectory, "synthesis"),
        Path.Combine(AppContext.BaseDirectory, "playbook"),
        parseResult.GetValue(suggestOption)),
    Console.Out,
    Console.Error,
    runners.Lens,
    runners.Synthesis,
    runners.Selection,
    cancellationToken));

var teamArgument = new Argument<string>("team") { Description = "Team name, unique ignoring case (ASCII letters only: \"Ärzte\" and \"ärzte\" are two teams)." };
var init = new Command("init", "Create a team's workspace in the local store.") { teamArgument };
init.SetAction((parseResult, cancellationToken) => WorkspaceCommand.InitAsync(
    parseResult.GetValue(teamArgument)!,
    parseResult.GetValue(databaseOption)!,
    Console.Out,
    Console.Error,
    cancellationToken));
var workspace = new Command("workspace", "Manage team workspaces in the local store.") { init };

Option<string> WorkspaceOption() => new("--team") { Description = "The team's workspace.", Required = true };
Argument<string> LabelArgument() => new("label") { Description = "The speaker label exactly as the transcript shows it." };

var listTeam = WorkspaceOption();
var list = new Command("list", "List a workspace's people with their pseudonyms and speaker labels.") { listTeam };
list.SetAction((parseResult, cancellationToken) => PeopleCommand.ListAsync(
    parseResult.GetValue(listTeam)!, parseResult.GetValue(databaseOption)!, Console.Out, Console.Error, cancellationToken));

var newTeam = WorkspaceOption();
var newLabel = LabelArgument();
var nameOption = new Option<string?>("--name") { Description = "The person's name, when the label isn't it (e.g. \"Speaker 2\"). Defaults to the label." };
var newPerson = new Command("new", "Add a person with the next pseudonym; the label becomes their first alias.") { newLabel, newTeam, nameOption };
newPerson.SetAction((parseResult, cancellationToken) => PeopleCommand.NewAsync(
    parseResult.GetValue(newTeam)!, parseResult.GetValue(newLabel)!, parseResult.GetValue(nameOption),
    parseResult.GetValue(databaseOption)!, Console.Out, Console.Error, cancellationToken));

var linkTeam = WorkspaceOption();
var linkLabel = LabelArgument();
var toOption = new Option<string>("--to") { Description = "The person: pseudonym (P3) or name.", Required = true };
var link = new Command("link", "Link a speaker label to an existing person.") { linkLabel, toOption, linkTeam };
link.SetAction((parseResult, cancellationToken) => PeopleCommand.LinkAsync(
    parseResult.GetValue(linkTeam)!, parseResult.GetValue(linkLabel)!, parseResult.GetValue(toOption)!,
    parseResult.GetValue(databaseOption)!, Console.Out, Console.Error, cancellationToken));

var mergeTeam = WorkspaceOption();
var firstPerson = new Argument<string>("person") { Description = "One person: pseudonym (P3) or name." };
var secondPerson = new Argument<string>("other") { Description = "The other person, a duplicate of the first." };
var merge = new Command("merge", "Merge two records of one person; the older pseudonym is kept.") { firstPerson, secondPerson, mergeTeam };
merge.SetAction((parseResult, cancellationToken) => PeopleCommand.MergeAsync(
    parseResult.GetValue(mergeTeam)!, parseResult.GetValue(firstPerson)!, parseResult.GetValue(secondPerson)!,
    parseResult.GetValue(databaseOption)!, Console.Out, Console.Error, cancellationToken));

var people = new Command("people", "Link speaker labels to people in a workspace (identity is decided by you, never a model).")
{
    list,
    newPerson,
    link,
    merge,
};

var templatesRoot = Path.Combine(AppContext.BaseDirectory, "consent-templates");
Option<string> PersonOption() => new("--person") { Description = "The person: pseudonym (P3) or name.", Required = true };
Option<string> ScopesOption() => new("--scopes")
{
    Description = "What they agreed to, comma-separated: group, role_profile, pairs, suggestions_about_me, transcript_retention, share_totals (form v4 or later).",
    Required = true,
};
Option<string?> DateOption() => new("--date") { Description = "When they agreed or withdrew (yyyy-mm-dd). Defaults to today." };
Option<string> TemplateOption(string what) => new("--template")
{
    Description = $"The consent form template {what}, e.g. v4 (the current form); there is no default. "
        + "The MCP server shows people only on v2 or later, which says that numbers and codes reach the coach's Claude app; ask needs v4 or later.",
    Required = true,
};

var consentNewTeam = WorkspaceOption();
var consentNewPerson = PersonOption();
var consentNew = new Command("new", "Print a plain-language consent form for a person (Markdown; redirect it to a file).") { consentNewPerson, consentNewTeam };
consentNew.SetAction((parseResult, cancellationToken) => ConsentCommand.NewAsync(
    parseResult.GetValue(consentNewTeam)!, parseResult.GetValue(consentNewPerson)!, templatesRoot,
    parseResult.GetValue(databaseOption)!, Console.Out, Console.Error, cancellationToken));

var recordTeam = WorkspaceOption();
var recordPerson = PersonOption();
var recordScopes = ScopesOption();
var recordDate = DateOption();
var fileOption = new Option<FileInfo>("--file") { Description = "The signed form; its hash and a copy are stored.", Required = true };
var templateOption = TemplateOption("the form was signed on");
var recordForm = new Command("record", "Record a signed consent form.") { recordPerson, recordTeam, fileOption, recordScopes, recordDate, templateOption };
recordForm.SetAction((parseResult, cancellationToken) => ConsentCommand.RecordAsync(
    parseResult.GetValue(recordTeam)!, parseResult.GetValue(recordPerson)!, parseResult.GetValue(fileOption)!,
    parseResult.GetValue(recordScopes)!, parseResult.GetValue(recordDate), parseResult.GetValue(templateOption), templatesRoot,
    parseResult.GetValue(databaseOption)!, Console.Out, Console.Error, cancellationToken));

var verbalTeam = WorkspaceOption();
var verbalPerson = PersonOption();
var verbalScopes = ScopesOption();
var verbalDate = DateOption();
var statementOption = new Option<string>("--statement") { Description = "What the person said when they agreed.", Required = true };
var verbalTemplate = TemplateOption("whose wording was read out to the person");
var verbal = new Command("verbal", "Record verbal consent (weaker evidence than a signed form).") { verbalPerson, verbalTeam, verbalScopes, statementOption, verbalTemplate, verbalDate };
verbal.SetAction((parseResult, cancellationToken) => ConsentCommand.VerbalAsync(
    parseResult.GetValue(verbalTeam)!, parseResult.GetValue(verbalPerson)!, parseResult.GetValue(verbalScopes)!,
    parseResult.GetValue(statementOption)!, parseResult.GetValue(verbalDate), parseResult.GetValue(verbalTemplate), templatesRoot,
    parseResult.GetValue(databaseOption)!, Console.Out, Console.Error, cancellationToken));

var withdrawTeam = WorkspaceOption();
var withdrawPerson = PersonOption();
var withdrawDate = DateOption();
var noteOption = new Option<string?>("--note") { Description = "How they withdrew, e.g. \"asked by email\"." };
var withdraw = new Command("withdraw", "Record that a person withdrew all consent; effective at once. To withdraw only some scopes, record a new verbal or signed consent with the scopes they keep.") { withdrawPerson, withdrawTeam, noteOption, withdrawDate };
withdraw.SetAction((parseResult, cancellationToken) => ConsentCommand.WithdrawAsync(
    parseResult.GetValue(withdrawTeam)!, parseResult.GetValue(withdrawPerson)!, parseResult.GetValue(noteOption),
    parseResult.GetValue(withdrawDate), parseResult.GetValue(databaseOption)!, Console.Out, Console.Error, cancellationToken));

var attestTeam = WorkspaceOption();
var attestScopes = ScopesOption();
var attestDate = DateOption();
var attestPeople = new Option<string[]>("--person")
{
    Description = "A person the agreement covers: pseudonym (P3) or name. Repeat it for each person; there is no \"all\".",
    Required = true,
};
var sourceOption = new Option<string>("--source") { Description = "The agreement and its date, e.g. \"Coaching agreement with Acme, signed 2026-09-30\".", Required = true };
var informedOption = new Option<bool>("--members-informed")
{
    Description = "You confirm you told each person that Huddlefield analyses them under this agreement, and how to withdraw.",
};
var agreementOption = new Option<FileInfo?>("--file") { Description = "The agreement; its hash and a copy are stored." };
var attestTemplate = TemplateOption("whose wording the agreement gave each person");
var attest = new Command(
    "attest",
    "Record consent given outside Huddlefield (e.g. a coaching agreement) for named people: the weakest evidence. "
    + "People with their own consent or a withdrawal are skipped (ADR 0008).")
{
    attestPeople, attestTeam, attestScopes, sourceOption, informedOption, agreementOption, attestTemplate, attestDate,
};
attest.SetAction((parseResult, cancellationToken) => ConsentCommand.AttestAsync(
    parseResult.GetValue(attestTeam)!, parseResult.GetValue(attestPeople) ?? [], parseResult.GetValue(attestScopes)!,
    parseResult.GetValue(sourceOption)!, parseResult.GetValue(informedOption), parseResult.GetValue(agreementOption),
    parseResult.GetValue(attestDate), parseResult.GetValue(attestTemplate), templatesRoot,
    parseResult.GetValue(databaseOption)!, Console.Out, Console.Error, cancellationToken));

var consentListTeam = WorkspaceOption();
var consentList = new Command("list", "Show each person's current consent.") { consentListTeam };
consentList.SetAction((parseResult, cancellationToken) => ConsentCommand.ListAsync(
    parseResult.GetValue(consentListTeam)!, parseResult.GetValue(databaseOption)!, Console.Out, Console.Error, cancellationToken));

var consent = new Command("consent", "Record consent per person and scope; the newest record counts.")
{
    consentNew,
    recordForm,
    verbal,
    withdraw,
    attest,
    consentList,
};

var trendTeam = WorkspaceOption();
var trendPerson = new Argument<string>("person") { Description = "The person: pseudonym (P3) or name." };
var trendPersonCommand = new Command("person", "Show a person's stored sessions and the patterns in them (needs their role_profile consent).")
{
    trendPerson,
    trendTeam,
};
trendPersonCommand.SetAction((parseResult, cancellationToken) => TrendCommand.PersonAsync(
    parseResult.GetValue(trendTeam)!, parseResult.GetValue(trendPerson)!, parseResult.GetValue(databaseOption)!,
    Console.Out, Console.Error, cancellationToken));
var trend = new Command("trend", "Trends across stored sessions, computed from stored numbers (never by a model).") { trendPersonCommand };

var totalsTeam = WorkspaceOption();
var totalsFrom = new Option<string>("--from") { Description = "First day of the period (yyyy-mm-dd).", Required = true };
var totalsTo = new Option<string>("--to") { Description = "Last day of the period (yyyy-mm-dd).", Required = true };
var totals = new Command(
    "totals",
    "Print team averages you may share, for example with management: no names and no meeting dates. Needs 3 or more meetings of 5 or more people who all agreed to share_totals. What was left out, and why, is shown to you separately (stderr).")
{
    totalsTeam,
    totalsFrom,
    totalsTo,
};
totals.SetAction((parseResult, cancellationToken) => TotalsCommand.RunAsync(
    parseResult.GetValue(totalsTeam)!, parseResult.GetValue(totalsFrom)!, parseResult.GetValue(totalsTo)!, parseResult.GetValue(databaseOption)!,
    Console.Out, Console.Error, cancellationToken));

var mcpTeam = WorkspaceOption();
var mcp = new Command(
    "mcp",
    "Serve the team's stored results to a Claude app over MCP (stdio): read-only, pseudonyms only, no model calls; tools that return people check their consent on every call.")
{
    mcpTeam,
};
mcp.SetAction(async (parseResult, cancellationToken) =>
{
    await using var input = Console.OpenStandardInput();
    await using var output = Console.OpenStandardOutput();
    return await McpCommand.RunAsync(
        parseResult.GetValue(mcpTeam)!, parseResult.GetValue(databaseOption)!, Path.Combine(AppContext.BaseDirectory, "lenses"),
        Path.Combine(AppContext.BaseDirectory, "playbook"), input, output, Console.Error, cancellationToken).ConfigureAwait(false);
});

var askQuestion = new Argument<string?>("question")
{
    Description = "What to ask about the team's stored meetings. Names in it become codes (P1) before anything is sent.",
    Arity = ArgumentArity.ZeroOrOne,
};
var askTeam = WorkspaceOption();
var askModel = new Option<string>("--model")
{
    Description = "Model from lenses/models.json (haiku, sonnet, opus).",
    HelpName = "name",
    DefaultValueFactory = _ => AskCommand.DefaultModel,
};
var askCodes = new Option<bool>("--codes") { Description = "Show people as codes (P1) in the answer instead of names." };
var askYes = new Option<bool>("--yes") { Description = "Send one question without asking first (paid; for scripts)." };
var askCheckOnly = new Option<bool>("--check-only") { Description = "Only check the team's store and the session tools (free, no API key)." };
var ask = new Command(
    "ask",
    "Ask Claude about the team's stored meetings (HUDDLEFIELD_ANTHROPIC_API_KEY; paid; stops before a question could cost more than $1.00, retried calls not counted). Shows what will be sent and waits for Enter; then you can ask follow-ups.")
{
    askQuestion,
    askTeam,
    askModel,
    askCodes,
    askYes,
    askCheckOnly,
};
ask.SetAction((parseResult, cancellationToken) =>
{
    if (OperatingSystem.IsWindows() && !Console.IsInputRedirected)
    {
        // Otherwise a typed name with a letter outside the console's code page (Łukasz) arrives changed and stays uncoded.
        Console.InputEncoding = Encoding.Unicode;
    }

    return AskCommand.RunAsync(
        new AskRequest(
            parseResult.GetValue(askQuestion), parseResult.GetValue(askTeam)!, parseResult.GetValue(databaseOption)!, parseResult.GetValue(askModel)!,
            parseResult.GetValue(askCodes), parseResult.GetValue(askYes), parseResult.GetValue(askCheckOnly)),
        Path.Combine(AppContext.BaseDirectory, "lenses"), () => new QuestionRunner(ChatClientFactory.CreateWithoutFallback()),
        Console.IsInputRedirected ? null : AskTerminal.FromConsole(), Console.Out, Console.Error, cancellationToken);
});

var root = new RootCommand(
    "Huddlefield: conversation analysis for coaches. " + MarkdownReport.IntendedUse
    + " Lenses, suggestions and questions (ask) use Claude, by Anthropic; Huddlefield is not affiliated with or endorsed by Anthropic.") { analyze, workspace, people, consent, trend, totals, ask, mcp };
root.Options.Add(databaseOption);
return await root.Parse(args).InvokeAsync().ConfigureAwait(false);
