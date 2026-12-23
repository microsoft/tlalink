using System;

namespace VeilTraceSample;

public sealed class LifetimeSubject : IDisposable
{
    private InvalidOperationException? failure;
    private bool disposed;
    private bool pending;

    public void Fail()
    {
        this.failure = new InvalidOperationException("synthetic failure");
        throw this.failure;
    }

    public void LateConsume()
    {
        if (!this.disposed || this.failure is null)
            throw new InvalidOperationException("Expected disposal after the original failure.");
        throw this.failure;
    }

    public void MarkPending() => this.pending = true;

    public bool AbortPending()
    {
        if (!this.disposed || !this.pending)
            throw new InvalidOperationException("Expected a disposed pending operation.");
        this.pending = false;
        return true;
    }

    public void Dispose() => this.disposed = true;
}
