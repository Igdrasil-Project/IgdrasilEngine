using IgdrasilEngine.Engine.Bifrost.Forge;

namespace IgdrasilProjectTests.Tests.Integration;

internal static class ForgeValidationOutput
{
    private static readonly object Gate = new();
    internal static void Write(ForgeLogMessage message)
    {
        var path = Environment.GetEnvironmentVariable("IGDRASIL_TEST_FORGE_LOG");
        if (string.IsNullOrWhiteSpace(path)) return;
        lock (Gate) File.AppendAllText(path,$"{message.Level} [{message.Category}] {message.Message}\n");
    }
}
