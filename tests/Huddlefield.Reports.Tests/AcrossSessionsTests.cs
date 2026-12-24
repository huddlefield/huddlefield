using Huddlefield.Core;

namespace Huddlefield.Reports.Tests;

public class AcrossSessionsTests
{
    [Fact]
    public void Section_ListsPatternsThenEmergingPerPerson_AndWhoIsLeftOut()
    {
        var section = MarkdownReport.RenderAcrossSessions(
            [
                new PersonTrend("Sarah Chen", 4,
                [
                    new TrendLine(TrendStrength.Pattern, 4, "Speaks well above an even share: 4 sessions in a row (48–61 % vs an even 25–33 %)."),
                    new TrendLine(TrendStrength.Emerging, 1, "Is interrupted: latest session (2 times per session)."),
                ]),
                new PersonTrend("Bea Novak", 1, []),
            ],
            ["Tom Ruiz"]);

        Assert.Equal(
            "\n## Across sessions\n\n"
            + "A pattern held in each of the person's latest 3 or more stored sessions; an emerging one only in the latest 1–2. "
            + "Computed from stored numbers, not by a model.\n"
            + "\n### Sarah Chen (4 sessions)\n\n"
            + "- Pattern: Speaks well above an even share: 4 sessions in a row (48–61 % vs an even 25–33 %).\n"
            + "- Emerging: Is interrupted: latest session (2 times per session).\n"
            + "\n### Bea Novak (1 session)\n\n"
            + "- Nothing stands out yet.\n"
            + "\nNo personal trend without role_profile consent: Tom Ruiz.\n",
            section);
    }
}
