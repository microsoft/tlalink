using System.Collections.Generic;

namespace VeilKindExample;

public sealed class RegisterClient
{
    private string? value;

    public void Set(string next) => this.value = next;

    public bool TrySet(string next)
    {
        if (this.value is not null) return false;
        this.value = next;
        return true;
    }
}

public sealed class RegisterNatClient
{
    private int? value;

    public void Set(int next) => this.value = next;

    public bool TrySet(int next)
    {
        if (this.value is not null) return false;
        this.value = next;
        return true;
    }
}

public sealed class LatchClient
{
    private string status = "unset";

    public bool TryFail()
    {
        if (this.status != "unset") return false;
        this.status = "failed";
        return true;
    }

    public bool TrySet()
    {
        if (this.status != "unset") return false;
        this.status = "set";
        return true;
    }
}

public sealed class OnceClient
{
    private string status = "empty";

    public bool Publish()
    {
        if (this.status != "empty") return false;
        this.status = "published";
        return true;
    }

    public void Start()
    {
        if (this.status != "published") return;
        this.status = "running";
    }
}

public sealed class CountingClient
{
    private int available = 2;

    public bool TryAcquire()
    {
        if (this.available == 0) return false;
        this.available--;
        return true;
    }

    public void Release()
    {
        if (this.available == 2) return;
        this.available++;
    }
}

public sealed class RundownClient
{
    private readonly object sync = new();
    private int active;
    private bool closed;
    private bool signaled;
    private bool failed;

    public bool TryEnter()
    {
        lock (this.sync)
        {
            if (this.closed) return false;
            this.active++;
            return true;
        }
    }

    public void Complete()
    {
        lock (this.sync)
        {
            this.active--;
            this.signaled = this.closed && this.active == 0;
        }
    }

    public void Fail()
    {
        lock (this.sync)
        {
            this.active--;
            this.failed = true;
            this.signaled = this.closed && this.active == 0;
        }
    }

    public void Close()
    {
        lock (this.sync)
        {
            this.closed = true;
            this.signaled = this.active == 0;
        }
    }

    public bool Wait()
    {
        lock (this.sync)
        {
            return this.signaled;
        }
    }
}

public sealed class ChannelClient
{
    private readonly Queue<string> items = new();
    private bool completed;

    public void Enqueue(string item)
    {
        if (!this.completed) this.items.Enqueue(item);
    }

    public void Abort()
    {
        this.completed = true;
        this.items.Clear();
    }
}

public sealed class CancellationClient
{
    private bool requested;
    private bool disposed;

    public void Dispose() => this.disposed = true;

    public void Cancel()
    {
        if (this.disposed) return;
        this.requested = true;
    }
}
