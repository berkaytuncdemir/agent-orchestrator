using AgentOrchestrator.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AgentOrchestrator.UnitTests.Infrastructure;

public sealed class SqliteResilienceTests
{
    [Theory]
    [InlineData(SqliteRetryingExecutionStrategy.SqliteBusy, true)]
    [InlineData(SqliteRetryingExecutionStrategy.SqliteLocked, true)]
    [InlineData(19, false)] // SQLITE_CONSTRAINT: retrying cannot help.
    [InlineData(1, false)] // SQLITE_ERROR
    public void Only_lock_contention_is_transient(int errorCode, bool transient) =>
        Assert.Equal(transient, SqliteRetryingExecutionStrategy.IsTransient(new SqliteException("sqlite failure", errorCode)));

    [Fact]
    public void Optimistic_concurrency_failures_are_never_retried() =>
        Assert.False(SqliteRetryingExecutionStrategy.IsTransient(new DbUpdateConcurrencyException("stale")));

    [Fact]
    public async Task Busy_operations_are_replayed_until_they_succeed()
    {
        await using var context = CreateContext(maxRetries: 4);
        var attempts = 0;

        await context.Database.CreateExecutionStrategy().ExecuteAsync(() =>
        {
            attempts++;
            return attempts < 3 ? throw new SqliteException("database is locked", SqliteRetryingExecutionStrategy.SqliteBusy) : Task.CompletedTask;
        });

        Assert.Equal(3, attempts);
    }

    [Fact]
    public async Task Non_transient_errors_fail_immediately()
    {
        await using var context = CreateContext(maxRetries: 4);
        var attempts = 0;

        var error = await Assert.ThrowsAsync<SqliteException>(() => context.Database.CreateExecutionStrategy().ExecuteAsync(() =>
        {
            attempts++;
            throw new SqliteException("UNIQUE constraint failed", 19);
        }));

        Assert.Equal(19, error.SqliteErrorCode);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task Retries_stop_at_the_configured_budget()
    {
        await using var context = CreateContext(maxRetries: 2);
        var attempts = 0;

        var error = await Assert.ThrowsAsync<RetryLimitExceededException>(() => context.Database.CreateExecutionStrategy().ExecuteAsync(() =>
        {
            attempts++;
            throw new SqliteException("database is locked", SqliteRetryingExecutionStrategy.SqliteBusy);
        }));

        Assert.Equal(3, attempts);
        Assert.IsType<SqliteException>(error.InnerException);
    }

    private static AppDbContext CreateContext(int maxRetries) =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite("Data Source=:memory:", sqlite => sqlite.ExecutionStrategy(
                dependencies => new SqliteRetryingExecutionStrategy(dependencies, maxRetries, TimeSpan.FromMilliseconds(5))))
            .Options);
}
