namespace VSCSExtension.Core;

/// <summary>
/// An example of state that the extension keeps. Replace it with the state of your extension.
/// </summary>
/// <remarks>
/// The MediatR handlers can run on any thread. So the counter is thread-safe.
/// </remarks>
public class Counter
{
    int _value;

    public int Value => Volatile.Read(ref _value);

    public int Increment() => Interlocked.Increment(ref _value);
}
