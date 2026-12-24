using System.Globalization;
using Huddlefield.Core;

namespace Huddlefield.Core.Tests;

// CI runs this class a second time with DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1, as on a Linux without ICU.
public class AccentFoldingTests
{
    // Independent of AccentFolding's own probe: without ICU, .NET knows no named culture.
    private static bool HasIcu()
    {
        try
        {
            _ = CultureInfo.GetCultureInfo("fr-FR");
            return true;
        }
        catch (CultureNotFoundException)
        {
            return false;
        }
    }

    [Fact]
    public void IsAvailable_ExactlyWhenTheSystemHasIcu() => Assert.Equal(HasIcu(), AccentFolding.IsAvailable);

    [Theory]
    [InlineData("José", "Jose")]
    [InlineData("Zoë Müller", "Zoe Muller")]
    [InlineData("Šárka Dvořák", "Sarka Dvorak")]
    [InlineData("François Œuvre", "Francois Œuvre")]
    [InlineData("Łukasz Søren", "Łukasz Søren")]
    [InlineData("Dana Lee", "Dana Lee")]
    public void Remove_DropsAccents_OrRefusesWithoutIcu(string name, string expected)
    {
        if (HasIcu())
        {
            Assert.Equal(expected, AccentFolding.Remove(name));
        }
        else
        {
            Assert.Throws<InvalidOperationException>(() => AccentFolding.Remove(name));
        }
    }
}
