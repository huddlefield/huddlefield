using Huddlefield.Store;

namespace Huddlefield.Cli.Tests;

public class StoreAccessTests
{
    [Fact]
    public void DbOption_DefaultStore_IsEmpty() => Assert.Empty(StoreAccess.DbOption(StorePaths.Default));

    [Fact]
    public void DbOption_OtherStore_NamesItsFullPath() =>
        Assert.Equal($" --db \"{Path.GetFullPath("practice.db")}\"", StoreAccess.DbOption("practice.db"));
}
