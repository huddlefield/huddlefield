namespace Huddlefield.Cli;

/// <summary>Where the coach types their answers to <c>huddlefield ask</c>.</summary>
/// <param name="Input">Read line by line.</param>
/// <param name="DiscardTyped">Drops what was typed but not read yet, so an Enter from before a coded question was shown can't
/// approve it.</param>
public sealed record AskTerminal(TextReader Input, Action DiscardTyped)
{
    public static AskTerminal FromConsole() => new(Console.In, () =>
    {
        while (Console.KeyAvailable)
        {
            Console.ReadKey(intercept: true);
        }
    });
}
