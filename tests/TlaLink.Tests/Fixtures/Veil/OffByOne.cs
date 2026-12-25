namespace VeilExample;
public sealed class Lamp
{
    public int Level { get; private set; }
    public void Raise()
    {
        if (Level <= 3) Level++;
    }
}
