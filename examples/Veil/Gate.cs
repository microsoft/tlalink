namespace VeilExample;

public sealed class Gate
{
    private readonly object sync = new();
    private bool occupied;
    private bool closed;
    private int attempts;

    public bool Enter()
    {
        System.Threading.Interlocked.Increment(ref attempts);
        lock (sync)
        {
            if (closed || occupied) return false;
            occupied = true;
            return true;
        }
    }

    public void Leave()
    {
        lock (sync) occupied = false;
    }

    public bool Close()
    {
        lock (sync)
        {
            if (occupied) return false;
            closed = true;
            return true;
        }
    }
}
