using System.Security.Cryptography;
using System.Text;

namespace CyutieVM.Core.Compile.Config;

/// <summary>Represents the inputs another build needs to reproduce a build.</summary>
internal sealed class BuildRecipe
{
    private BuildRecipe(string toml)
    {
        Toml = toml;
    }

    public string Toml { get; }

    public static BuildRecipe Of(string? mark, string? nonce, string inputPath, string? configPath)
    {
        var text = new StringBuilder();
        text.AppendLine("# Written by a build. A build given this mark, this nonce and")
            .AppendLine("# this document reproduces the same artifact on a compiler whose digests match.")
            .AppendLine("schema = 1")
            .AppendLine()
            .AppendLine("[built]")
            .AppendLine($"mark = \"{mark ?? "anonymous"}\"")
            .AppendLine($"nonce = \"{nonce ?? "chosen"}\"")
            .AppendLine($"input = \"{Digest(inputPath)}\"")
            .AppendLine($"config = \"{(configPath is null ? "none" : Digest(configPath))}\"")
            .AppendLine()
            .AppendLine("# The three that decide an artifact. The runtime's types are cloned into every one,")
            .AppendLine("# the core holds every lowering decision and the tool matters least of the three.")
            .AppendLine("[compiler]");

        foreach (var name in (string[])["CyutieVM.Runtime", "CyutieVM.Core", "CyutieVM"])
            text.AppendLine($"{name.Replace('.', '-').ToLowerInvariant()} = \"{GetAssemblyDigest(name)}\"");

        return new BuildRecipe(text.ToString());
    }

    private static string GetAssemblyDigest(string name)
    {
        var beside = Path.GetDirectoryName(typeof(BuildRecipe).Assembly.Location);

        return beside is null ? "unknown" : Digest(Path.Combine(beside, name + ".dll"));
    }

    private static string Digest(string path)
    {
        if (!File.Exists(path)) return "missing";

        using var file = File.OpenRead(path);

        return Convert.ToHexStringLower(SHA256.HashData(file));
    }
}
