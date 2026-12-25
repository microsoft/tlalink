using System;
using TlaLink.Runtime;

namespace VeilTraceSample;

public static class CleanLifetimeHost
{
    public static void Main(string[] args)
    {
        var resource = new LifetimeSubject();
        using (resource)
        {
            resource.MarkPending();
        }
        bool aborted = resource.AbortPending();
        if (!aborted)
            throw new InvalidOperationException("Pending operation was not aborted.");
        TraceRuntime.Complete(args[0]);
    }
}
