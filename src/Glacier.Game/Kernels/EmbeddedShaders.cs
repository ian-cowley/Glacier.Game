namespace Glacier.Game.Kernels;

using System;
using System.IO;

internal static class EmbeddedShaders
{
    public static byte[] LoadResource(string suffix)
    {
        var asm = typeof(EmbeddedShaders).Assembly;
        foreach (string name in asm.GetManifestResourceNames())
        {
            if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                using Stream? stream = asm.GetManifestResourceStream(name);
                if (stream == null) break;
                byte[] buffer = new byte[stream.Length];
                stream.ReadExactly(buffer);
                return buffer;
            }
        }

        string diskPath = Path.Combine(AppContext.BaseDirectory, "Kernels", "Compiled", suffix);
        if (File.Exists(diskPath))
        {
            return File.ReadAllBytes(diskPath);
        }

        throw new FileNotFoundException($"Embedded shader/kernel resource '{suffix}' was not found.", suffix);
    }

    public static byte[]? TryLoadResource(string suffix)
    {
        try
        {
            return LoadResource(suffix);
        }
        catch
        {
            return null;
        }
    }

    internal static string LoadCityMetalShaderSource()
    {
        byte[] bytes = LoadResource("city_metal.metal");
        return System.Text.Encoding.UTF8.GetString(bytes);
    }
}
