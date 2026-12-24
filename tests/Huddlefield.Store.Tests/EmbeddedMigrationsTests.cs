namespace Huddlefield.Store.Tests;

public class EmbeddedMigrationsTests
{
    [Fact]
    public void Parse_OrdersByNumberAndKeepsNameAndSql()
    {
        var migrations = EmbeddedMigrations.Parse([("0002_second.sql", "B"), ("0001_first.sql", "A")]);

        Assert.Equal([new Migration(1, "first", "A"), new Migration(2, "second", "B")], migrations);
    }

    [Fact]
    public void Parse_NoFiles_IsEmpty() => Assert.Empty(EmbeddedMigrations.Parse([]));

    [Theory]
    [InlineData("1_short_number.sql")]
    [InlineData("0001-dash.sql")]
    [InlineData("0001_Upper.sql")]
    [InlineData("0001_.sql")]
    [InlineData("0000_zero.sql")]
    public void Parse_BadFileName_Throws(string fileName)
    {
        var ex = Assert.Throws<InvalidDataException>(() => EmbeddedMigrations.Parse([(fileName, "")]));

        Assert.Contains(fileName, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_Gap_Throws()
    {
        var ex = Assert.Throws<InvalidDataException>(
            () => EmbeddedMigrations.Parse([("0001_first.sql", ""), ("0003_third.sql", "")]));

        Assert.Contains("0002", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_DuplicateNumber_Throws()
    {
        var ex = Assert.Throws<InvalidDataException>(
            () => EmbeddedMigrations.Parse([("0001_first.sql", ""), ("0001_again.sql", "")]));

        Assert.Contains("0001", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_ReadsTheEmbeddedScriptsInOrder()
    {
        var migrations = EmbeddedMigrations.Load();

        Assert.Equal(Enumerable.Range(1, migrations.Count), migrations.Select(m => m.Number));
        Assert.All(migrations, m => Assert.False(string.IsNullOrWhiteSpace(m.Sql)));
    }
}
