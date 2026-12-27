using System.Collections;
using Mapify.Core;

namespace Mapify.Core.Tests;

public class GuardedCoroutineTests
{
    [Fact]
    public void CancellationWhileAChildIsSuspendedDisposesTheStackExactlyOnce()
    {
        bool active = true;
        int childSteps = 0, childDisposed = 0, parentDisposed = 0, parentContinued = 0;
        IEnumerator Child()
        {
            try { while (true) { childSteps++; yield return "child wait"; } }
            finally { childDisposed++; }
        }
        IEnumerator Parent()
        {
            try { yield return Child(); parentContinued++; }
            finally { parentDisposed++; }
        }
        var operation = new GuardedCoroutine(Parent(), complete => Assert.False(complete),
            error => Assert.Fail(error.ToString()), () => active);
        Assert.True(operation.MoveNext());
        Assert.Equal("child wait", operation.Current);
        active = false;
        Assert.False(operation.MoveNext());
        operation.Dispose();
        Assert.Equal(1, childSteps);
        Assert.Equal(1, childDisposed);
        Assert.Equal(1, parentDisposed);
        Assert.Equal(0, parentContinued);
    }

    [Fact]
    public void AChildFailureIsReportedAndDisposesItsParent()
    {
        var cause = new InvalidDataException("child scene failed");
        int released = 0;
        Exception failure = null;
        IEnumerator Child() { yield return null; throw cause; }
        IEnumerator Parent()
        {
            try { yield return Child(); }
            finally { released++; }
        }
        using var operation = new GuardedCoroutine(Parent(), complete => Assert.False(complete), error => failure = error);
        Assert.True(operation.MoveNext());
        Assert.False(operation.MoveNext());
        Assert.Same(cause, failure);
        Assert.Equal(1, released);
    }

    [Fact]
    public void ACompletedChildResumesItsParent()
    {
        IEnumerator Child() { yield return "child"; }
        IEnumerator Parent() { yield return Child(); yield return "parent"; }
        using var operation = new GuardedCoroutine(Parent(), complete => Assert.True(complete), error => Assert.Fail(error.ToString()));
        Assert.True(operation.MoveNext());
        Assert.Equal("child", operation.Current);
        Assert.True(operation.MoveNext());
        Assert.Equal("parent", operation.Current);
        Assert.False(operation.MoveNext());
    }

    [Fact]
    public void AFailedLoadReleasesResourcesAndPreservesTheCause()
    {
        var cause = new InvalidDataException("broken bundle");
        int released = 0, cleanup = 0;
        Exception failure = null;
        IEnumerator Steps()
        {
            try { yield return "loading"; throw cause; }
            finally { released++; }
        }
        using var operation = new GuardedCoroutine(Steps(), complete =>
        {
            Assert.False(complete);
            cleanup++;
        }, error => failure = error);
        Assert.True(operation.MoveNext());
        Assert.Equal("loading", operation.Current);
        Assert.False(operation.MoveNext());
        Assert.Same(cause, failure);
        Assert.Equal(1, released);
        Assert.Equal(1, cleanup);
        Assert.Null(operation.Current);
        Assert.False(operation.MoveNext());
    }

    [Fact]
    public void CancellationReleasesResourcesWithoutReportingALoadFailure()
    {
        int released = 0, cleanup = 0, faults = 0;
        IEnumerator Steps()
        {
            try { while (true) yield return null; }
            finally { released++; }
        }
        var operation = new GuardedCoroutine(Steps(), complete =>
        {
            Assert.False(complete);
            cleanup++;
        }, _ => faults++);
        Assert.True(operation.MoveNext());
        operation.Dispose();
        operation.Dispose();
        Assert.False(operation.MoveNext());
        Assert.Equal(1, released);
        Assert.Equal(1, cleanup);
        Assert.Equal(0, faults);
    }

    [Fact]
    public void ACompletedLoadReportsCompletionExactlyOnce()
    {
        int cleanup = 0;
        IEnumerator Steps() { yield return null; }
        var operation = new GuardedCoroutine(Steps(), complete =>
        {
            Assert.True(complete);
            cleanup++;
        }, error => Assert.Fail(error.ToString()));
        Assert.True(operation.MoveNext());
        Assert.False(operation.MoveNext());
        operation.Dispose();
        Assert.Equal(1, cleanup);
    }

    [Fact]
    public void CleanupFailureDoesNotHideTheOriginalLoadFailure()
    {
        var original = new InvalidDataException("broken scene");
        var cleanup = new InvalidOperationException("cleanup failed");
        Exception failure = null;
        IEnumerator Steps() { yield return null; throw original; }
        using var operation = new GuardedCoroutine(Steps(), _ => throw cleanup, error => failure = error);
        operation.MoveNext();
        Assert.False(operation.MoveNext());
        var aggregate = Assert.IsType<AggregateException>(failure);
        Assert.Contains(original, aggregate.InnerExceptions);
        Assert.Contains(cleanup, aggregate.InnerExceptions);
    }
}
