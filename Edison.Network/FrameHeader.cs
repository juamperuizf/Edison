namespace Edison.Network;

// Los tres campos fijos que se leen antes de DATOS.
public sealed class FrameHeader
{
    public string Header { get; }
    public short Cmd { get; }
    public int DataLength { get; }

    public FrameHeader(string header, short cmd, int dataLength)
    {
        Header = header;
        Cmd = cmd;
        DataLength = dataLength;
    }
}
