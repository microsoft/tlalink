namespace Counting;

public static class Client
{
    public static uint Run(uint id)
    {
        Port.Call(Port.Acquire, id);
        try
        {
            return Port.Call(Port.Read, id);
        }
        finally
        {
            Port.Call(Port.Release, id);
        }
    }
}
