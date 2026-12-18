using System.IO;

public abstract class Message
{
    public long rpc { get; set; }
    public long actorId { get; set; }
    public string error { get; set; }

    public abstract void Write(Stream stream);
    public abstract void Read(Stream stream);
}