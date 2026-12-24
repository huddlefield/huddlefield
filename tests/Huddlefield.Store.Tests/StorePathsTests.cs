namespace Huddlefield.Store.Tests;

public class StorePathsTests
{
    [Fact]
    public void Default_IsHuddlefieldDbInTheUserProfile()
    {
        var expected = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".huddlefield", "huddlefield.db");

        Assert.Equal(expected, StorePaths.Default);
    }
}
