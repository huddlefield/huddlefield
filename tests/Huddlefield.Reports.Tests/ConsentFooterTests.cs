using Huddlefield.Core;

namespace Huddlefield.Reports.Tests;

public class ConsentFooterTests
{
    private static ConsentRecord Record(ConsentMethod method, string? template = null, string? statement = null) => new(
        Guid.NewGuid(), Guid.NewGuid(), method, new HashSet<ConsentScope> { ConsentScope.RoleProfile, ConsentScope.Group },
        new DateOnly(2026, 10, 20), DateTimeOffset.UtcNow, "coach", template, template is null ? null : "ab12",
        template is null ? null : "signed.pdf", statement);

    [Fact]
    public void Footer_HasOneLinePerPersonWithMethodDateAndScopes()
    {
        var footer = MarkdownReport.RenderConsent(
        [
            new ConsentBasis("Sarah Chen", Record(ConsentMethod.SignedForm, template: "v1")),
            new ConsentBasis("Tom Ruiz", Record(ConsentMethod.Verbal, statement: "Yes.")),
            new ConsentBasis("Bea Novak", Record(ConsentMethod.CoachAttested, statement: "Coaching agreement with Acme,\nsigned 2026-09-30")),
        ]);

        Assert.Equal(
            "\n---\n\nIntended use: a coach's own team-development work with the team's agreement; not for hiring, "
            + "promotion, pay, discipline, performance rating or any decision about a person.\n\nConsent: checked per person before analysis.\n"
            + "- Sarah Chen: signed form v1, given 2026-10-20 (group, role_profile)\n"
            + "- Tom Ruiz: verbal (weaker evidence), given 2026-10-20 (group, role_profile)\n"
            + "- Bea Novak: coach-attested (weakest evidence) under \"Coaching agreement with Acme, signed 2026-09-30\", given 2026-10-20 (group, role_profile)\n",
            footer);
    }

    [Fact]
    public void Withdrawal_IsNeverABasis() =>
        Assert.Throws<ArgumentException>(() => MarkdownReport.RenderConsent([new ConsentBasis("Sarah Chen", Record(ConsentMethod.Withdrawal))]));
}
