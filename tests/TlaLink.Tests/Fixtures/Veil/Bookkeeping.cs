namespace VeilExample;
public sealed class Lamp
{
    public int Level { get; private set; }
    public long ButtonPresses { get; private set; }
    public void Raise()
    {
        ButtonPresses += 1;
        if (Level < 3) Level++;
    }
}
