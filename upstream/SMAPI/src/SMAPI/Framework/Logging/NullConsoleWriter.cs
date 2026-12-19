#if SMAPI_NO_JIT
using StardewModdingAPI.Internal.ConsoleWriting;

namespace StardewModdingAPI.Framework.Logging;

/// <summary>A console writer which discards output, used by hosts without a terminal (no-JIT builds log to file and the optional host log sink instead).</summary>
internal sealed class NullConsoleWriter : IConsoleWriter
{
    /*********
    ** Accessors
    *********/
    /// <summary>The singleton instance.</summary>
    public static NullConsoleWriter Instance { get; } = new();


    /*********
    ** Public methods
    *********/
    /// <summary>Construct an instance.</summary>
    private NullConsoleWriter() { }

    /// <inheritdoc />
    public void WriteLine(string message, ConsoleLogLevel level)
    {
        // deliberately no-op: no terminal is available on the host
    }
}
#endif
