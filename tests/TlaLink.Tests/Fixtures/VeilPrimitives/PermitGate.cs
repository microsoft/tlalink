using System;

namespace VeilPrimitiveExample;

public sealed class PermitGate
{
    private readonly object sync = new();
    private int count;
    private bool closed;
    private bool signaled;

    public bool TryEnter()
    {
        lock (this.sync)
        {
            if (this.closed || this.count == 2) return false;
            this.count++;
            return true;
        }
    }

    public void Exit()
    {
        lock (this.sync)
        {
            if (this.count == 0) throw new InvalidOperationException("No active entrant.");
            this.count--;
            this.signaled = this.closed && this.count == 0;
        }
    }

    public void Close()
    {
        lock (this.sync)
        {
            this.closed = true;
            this.signaled = this.count == 0;
        }
    }
}
