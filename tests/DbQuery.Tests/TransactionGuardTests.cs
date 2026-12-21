using DbQuery.Firebird;

namespace DbQuery.Tests;

public class TransactionGuardTests
{
    private readonly List<string> _calls = [];

    private Task<bool> Leave(bool inTransaction, PendingChoice choice, Exception? commitError = null) =>
        TransactionGuard.CanLeaveAsync(inTransaction,
            () => { _calls.Add("ask"); return Task.FromResult(choice); },
            () => { _calls.Add("commit"); return commitError is null ? Task.CompletedTask : Task.FromException(commitError); },
            () => { _calls.Add("rollback"); return Task.CompletedTask; });

    [Fact]
    public async Task NoTransaction_ReturnsTrue_WithoutAsking()
    {
        Assert.True(await Leave(false, PendingChoice.Cancel));
        Assert.Empty(_calls);
    }

    [Fact]
    public async Task Cancel_ReturnsFalse_AndTouchesNothing()
    {
        Assert.False(await Leave(true, PendingChoice.Cancel));
        Assert.Equal(["ask"], _calls);
    }

    [Fact]
    public async Task Commit_Commits_AndReturnsTrue()
    {
        Assert.True(await Leave(true, PendingChoice.Commit));
        Assert.Equal(["ask", "commit"], _calls);
    }

    [Fact]
    public async Task Rollback_RollsBack_AndReturnsTrue()
    {
        Assert.True(await Leave(true, PendingChoice.Rollback));
        Assert.Equal(["ask", "rollback"], _calls);
    }

    [Fact]
    public async Task FailingCommit_Throws_AndNeverRollsBack()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Leave(true, PendingChoice.Commit, new InvalidOperationException("x")));
        Assert.Equal(["ask", "commit"], _calls);
    }
}
