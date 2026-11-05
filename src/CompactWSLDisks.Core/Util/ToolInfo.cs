using System.Reflection;

namespace CompactWSLDisks.Util;

internal static class ToolInfo
{
    public const string Name = "CompactWSLDisks";

    public static string Version
    {
        get
        {
            Assembly asm = typeof(ToolInfo).Assembly;
            string? informational = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrEmpty(informational))
            {
                int plus = informational!.IndexOf('+');
                return plus > 0 ? informational.Substring(0, plus) : informational;
            }

            return asm.GetName().Version?.ToString(3) ?? "?";
        }
    }
}
