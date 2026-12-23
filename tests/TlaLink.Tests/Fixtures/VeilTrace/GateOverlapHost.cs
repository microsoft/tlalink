using System;
using System.Threading;
using System.Threading.Tasks;
using TlaLink.Runtime;

namespace VeilPrimitiveExample;

public static class GateOverlapHost
{
    public static void Main(string[] args)
    {
        var client = new GateClient();
        using var firstAdmitted = new ManualResetEventSlim();
        using var secondAdmitted = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        Task Worker(ManualResetEventSlim admitted) => Task.Run(() =>
        {
            if (!client.TryEnter())
                throw new InvalidOperationException("Expected admission.");
            admitted.Set();
            if (!release.Wait(TimeSpan.FromSeconds(30)))
                throw new TimeoutException("Release was not signaled.");
            client.Exit();
        });

        Task first = Worker(firstAdmitted);
        Task? second = null;
        try
        {
            if (!firstAdmitted.Wait(TimeSpan.FromSeconds(30)))
                throw new TimeoutException("First worker did not admit.");
            second = Worker(secondAdmitted);
            if (!secondAdmitted.Wait(TimeSpan.FromSeconds(30)))
                throw new TimeoutException("Second worker did not admit.");
            client.Close();
        }
        finally
        {
            release.Set();
        }
        Task.WaitAll(first, second ?? throw new InvalidOperationException("Missing second worker."));
        TraceRuntime.Complete(args[0]);
    }
}
