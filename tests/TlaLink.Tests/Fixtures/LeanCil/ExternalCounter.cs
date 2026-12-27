namespace LeanCilExample;

public static class ExternalCounter
{
    public static int Read(int value) => System.Threading.Volatile.Read(ref value);
}
