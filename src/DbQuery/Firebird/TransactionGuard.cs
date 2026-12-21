namespace DbQuery.Firebird;

public enum PendingChoice { Commit, Rollback, Cancel }

public static class TransactionGuard
{
    /// <summary>True when the session may be left. A failing commit or rollback propagates: the caller must stay.</summary>
    public static async Task<bool> CanLeaveAsync(bool inTransaction, Func<Task<PendingChoice>> ask,
        Func<Task> commit, Func<Task> rollback)
    {
        if (!inTransaction) return true;
        switch (await ask())
        {
            case PendingChoice.Commit: await commit(); return true;
            case PendingChoice.Rollback: await rollback(); return true;
            default: return false;
        }
    }
}
