namespace VeilPrimitiveExample;

public sealed class GateClient
{
    private readonly PermitGate gate = new();

    public bool TryEnter()
    {
        bool accepted = this.gate.TryEnter();
        return accepted;
    }

    public void Exit()
    {
        this.gate.Exit();
    }

    public void Close()
    {
        this.gate.Close();
    }
}
