namespace EssExplorer.Core.Decoding;

/// <summary>The data does not match the expected layout. Every decoding failure raises this.</summary>
public class DecodeException : Exception
{
    public DecodeException(string message)
        : base(message) { }

    public DecodeException() { }

    public DecodeException(string message, Exception innerException)
        : base(message, innerException) { }
}

/// <summary>An inferred structure was not found exactly once (see <see cref="Actor"/>).</summary>
public sealed class LocateException : DecodeException
{
    public LocateException(string message)
        : base(message) { }

    public LocateException() { }

    public LocateException(string message, Exception innerException)
        : base(message, innerException) { }
}
