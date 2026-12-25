namespace LeanCilExample;

public static class RundownLeaf
{
    public static uint Complete(uint active) => Decrement(active);

    private static uint Decrement(uint active) => active - 1;
}
