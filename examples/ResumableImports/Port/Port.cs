namespace Counting;

// The proof supplies responses at this boundary, not an implementation of a semaphore.
public static class Port
{
    public const uint Acquire = 1, Read = 2, Release = 3;

    public static uint Call(uint operation, uint client) => client;
}
