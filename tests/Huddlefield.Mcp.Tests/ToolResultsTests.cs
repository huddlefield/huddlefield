using Huddlefield.Store;
using Microsoft.Data.Sqlite;

namespace Huddlefield.Mcp.Tests;

/// <summary>How exceptions become tool errors (ADR 0013): a category, a retryable flag and a fixed message.</summary>
public sealed class ToolResultsTests
{
    // SQLITE_BUSY (5) and SQLITE_LOCKED (6) clear once the writer commits; SQLITE_NOTADB (26) doesn't.
    [Theory]
    [InlineData(5, true)]
    [InlineData(6, true)]
    [InlineData(26, false)]
    public void StoreErrors_AreUnavailable_RetryableOnlyWhenTransient(int sqliteCode, bool retryable)
    {
        var error = ToolResults.From(new SqliteException("database is locked at C:\\Users\\dana\\huddlefield.db", sqliteCode));

        Assert.Equal(new ToolError(ToolCategory.Unavailable, retryable, error.Message), error);
        Assert.DoesNotContain("dana", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(StoreUnavailableReason.Missing)]
    [InlineData(StoreUnavailableReason.OlderSchema)]
    [InlineData(StoreUnavailableReason.NewerSchema)]
    public void UnusableStore_IsUnavailableAndNotRetryable(StoreUnavailableReason reason)
    {
        var error = ToolResults.From(new StoreUnavailableException(reason));

        Assert.Equal(ToolCategory.Unavailable, error.Category);
        Assert.False(error.Retryable);
        Assert.DoesNotContain(ToolResults.InternalMessage, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void UnspecifiedReason_GetsTheGenericMessageNotItsText()
    {
        var error = ToolResults.From(new StoreUnavailableException(@"P3 is Dana Leeworth, see C:\secret"));

        Assert.Equal(new ToolError(ToolCategory.Unavailable, false, ToolResults.InternalMessage), error);
    }

    [Fact]
    public void AnythingElse_IsInternalWithoutItsText()
    {
        var error = ToolResults.From(new InvalidOperationException("P3 is Dana Leeworth, see C:\\secret"));

        Assert.Equal(new ToolError(ToolCategory.Internal, false, ToolResults.InternalMessage), error);
    }

    [Fact]
    public void MessageOnlyFailure_StillReportsTheFixedInternalError()
    {
        var error = ToolResults.From(new ToolFailure("P3 is Dana Leeworth"));

        Assert.Equal(new ToolError(ToolCategory.Internal, false, ToolResults.InternalMessage), error);
    }
}
