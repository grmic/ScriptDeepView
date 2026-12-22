using System.Text.RegularExpressions;

namespace ScriptDeepView.Core.Detection;

/// <summary>Analyse de la ligne shebang (<c>#!/usr/bin/env python3</c>).</summary>
public static partial class Shebang
{
    /// <summary>Indique si des octets commencent par <c>#!</c> (après un BOM UTF-8 éventuel).</summary>
    public static bool StartsWithShebang(ReadOnlySpan<byte> data)
    {
        if (data.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            data = data[3..];
        }

        return data.StartsWith("#!"u8);
    }

    /// <summary>Lit les premiers octets d'un fichier et indique s'il commence par un shebang.</summary>
    public static bool FileStartsWithShebang(string path)
    {
        try
        {
            Span<byte> head = stackalloc byte[5];
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.None);
            var read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
            return StartsWithShebang(head[..read]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Extrait l'interpréteur d'une première ligne, ou <c>null</c> en l'absence de shebang.</summary>
    /// <returns>Nom de base de l'interpréteur (ex. <c>python3.11</c>), sans chemin.</returns>
    public static string? GetInterpreter(string content)
    {
        if (!content.StartsWith("#!", StringComparison.Ordinal))
        {
            return null;
        }

        var end = content.IndexOfAny(['\r', '\n']);
        var line = (end < 0 ? content[2..] : content[2..end]).Trim();
        var parts = line.Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return null;
        }

        var exe = BaseName(parts[0]);
        if (exe == "env")
        {
            // /usr/bin/env [-S] [VAR=val] interpréteur
            var next = parts.Skip(1).FirstOrDefault(p => !p.StartsWith('-') && !p.Contains('=', StringComparison.Ordinal));
            return next is null ? null : BaseName(next);
        }

        return exe;
    }

    /// <summary>Sépare le nom d'interpréteur de son éventuel numéro de version (python3.11 → python3, 3.11).</summary>
    public static (string Name, string? Version) SplitVersion(string interpreter)
    {
        var m = InterpreterVersion().Match(interpreter);
        if (!m.Success)
        {
            return (interpreter, null);
        }

        var name = m.Groups["name"].Value;
        var version = m.Groups["ver"].Success ? m.Groups["ver"].Value : null;
        // « python3 » est un nom d'interpréteur à part entière.
        if (version is not null && LanguageCatalog.Interpreters.ContainsKey(name + version))
        {
            return (name + version, version);
        }

        if (version is not null && version.Contains('.', StringComparison.Ordinal) && LanguageCatalog.Interpreters.ContainsKey(name + version.Split('.')[0]))
        {
            return (name + version.Split('.')[0], version);
        }

        return (name, version);
    }

    private static string BaseName(string path)
    {
        var idx = path.LastIndexOfAny(['/', '\\']);
        var name = idx >= 0 ? path[(idx + 1)..] : path;
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    [GeneratedRegex(@"^(?<name>[A-Za-z][A-Za-z\-_]*?)(?<ver>\d+(\.\d+)*)?$")]
    private static partial Regex InterpreterVersion();
}
