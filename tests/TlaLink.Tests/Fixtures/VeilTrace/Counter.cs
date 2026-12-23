using TlaLink.Runtime;

namespace VeilTraceSample;

public sealed class Counter
{
    private readonly object gate = new();
    private int level;

    public void Raise(int delta)
    {
        lock (gate)
        {
            if (level < 3 && delta == 1)
            {
                level += delta;
            }
        }
    }

    public static void Main(string[] args)
    {
        var counter = new Counter();
        for (int i = 0; i < 3; i++) counter.Raise(1);
        TraceRuntime.Complete(args[0]);
    }
}
