using System;
using System.Threading.Tasks;
using TlaLink.Runtime;

namespace VeilTraceSample;

public static class FaultLifetimeHost
{
    public static void Main(string[] args)
    {
        var resource = new LifetimeSubject();
        var faulted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var afterDisposal = new TaskCompletionSource<TraceHandoff>(TaskCreationOptions.RunContinuationsAsynchronously);
        Exception? original = null;
        Task consumer = faulted.Task.ContinueWith(task =>
        {
            TraceRuntime.AcceptHandoff(afterDisposal.Task.GetAwaiter().GetResult());
            try
            {
                task.GetAwaiter().GetResult();
                throw new InvalidOperationException("The operation unexpectedly completed.");
            }
            catch (InvalidOperationException error) when (ReferenceEquals(error, original))
            {
            }
            try
            {
                resource.LateConsume();
                throw new InvalidOperationException("Late consumption unexpectedly succeeded.");
            }
            catch (InvalidOperationException error) when (ReferenceEquals(error, original))
            {
            }
        });
        try
        {
            using (resource)
            {
                try
                {
                    resource.Fail();
                }
                catch (InvalidOperationException error)
                {
                    original = error;
                    faulted.SetException(error);
                    throw;
                }
            }
        }
        catch (InvalidOperationException error)
        {
            if (!ReferenceEquals(error, original))
                throw new InvalidOperationException("The failure changed during disposal.");
        }
        afterDisposal.SetResult(TraceRuntime.CaptureHandoff());
        consumer.GetAwaiter().GetResult();
        TraceRuntime.Complete(args[0]);
    }
}
