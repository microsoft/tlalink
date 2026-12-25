namespace VeilExample;

public sealed class Lamp
{
    public int Level { get; private set; }
    public int ButtonPresses { get; private set; }

    public void Raise()
    {
        ButtonPresses++;
        if (Level < 3) Level++;
    }
}
