using System;
using TlaLink.Runtime;

namespace VeilPrimitiveExample;

public static class GateTraceHost
{
    public static void Main(string[] args)
    {
        var client = new GateClient();
        if (!client.TryEnter() || !client.TryEnter())
            throw new InvalidOperationException("Expected two admissions.");
        client.Close();
        client.Exit();
        client.Exit();
        TraceRuntime.Complete(args[0]);
    }
}
