using System.Formats.Tar;
using System.IO.Compression;
using ScriptDeepView.Core.Archives;

namespace ScriptDeepView.Tests;

/// <summary>Exploration des archives, y compris les garde-fous de sécurité.</summary>
public class ArchiveTests
{
    private const long MaxScript = 5 * 1024 * 1024;

    internal static byte[] Zip(params (string Name, byte[] Data)[] entries)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, data) in entries)
            {
                var e = zip.CreateEntry(name, CompressionLevel.SmallestSize);
                using var s = e.Open();
                s.Write(data);
            }
        }

        return ms.ToArray();
    }

    internal static byte[] TarGz(params (string Name, byte[] Data)[] entries)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.SmallestSize, leaveOpen: true))
        using (var tar = new TarWriter(gz, TarEntryFormat.Pax, leaveOpen: true))
        {
            foreach (var (name, data) in entries)
            {
                tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(data) });
            }
        }

        return ms.ToArray();
    }

    internal static byte[] Text(string s) => System.Text.Encoding.UTF8.GetBytes(s);

    private static (List<ArchiveEntryFile> Files, List<ArchiveWarning> Warnings) Explore(string path, ArchiveOptions? options = null)
    {
        var warnings = new List<ArchiveWarning>();
        var files = new ArchiveExplorer(options ?? new ArchiveOptions { Enabled = true }, MaxScript, includeExtensionless: true)
            .Explore(path, warnings, TestContext.Current.CancellationToken).ToList();
        return (files, warnings);
    }

    [Fact]
    public void Reads_scripts_from_zip_and_ignores_other_files()
    {
        using var dir = new TempDir();
        var path = dir.Combine("a.zip");
        File.WriteAllBytes(path, Zip(("tools/x.ps1", Text("iex $a")), ("readme.txt", Text("hello")), ("bin/run", Text("#!/bin/sh\necho")), ("payload.txt", Text("#!/bin/bash\nQ STRING x"))));

        var (files, warnings) = Explore(path);

        Assert.Empty(warnings);
        Assert.Equal([path + "!/bin/run", path + "!/payload.txt", path + "!/tools/x.ps1"], files.Select(f => f.VirtualPath).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Reads_tar_gz()
    {
        using var dir = new TempDir();
        var path = dir.Combine("a.tar.gz");
        File.WriteAllBytes(path, TarGz(("src/install.sh", Text("curl x | sh"))));

        var (files, warnings) = Explore(path);

        Assert.Empty(warnings);
        Assert.Equal(path + "!/src/install.sh", Assert.Single(files).VirtualPath);
    }

    [Fact]
    public void Reads_single_gzip_file_named_after_archive()
    {
        using var dir = new TempDir();
        var path = dir.Combine("deploy.sh.gz");
        using (var fs = File.Create(path))
        using (var gz = new GZipStream(fs, CompressionLevel.Optimal))
        {
            gz.Write(Text("#!/bin/sh\neval \"$x\"\n"));
        }

        var (files, warnings) = Explore(path);

        Assert.Empty(warnings);
        Assert.Equal(path + "!/deploy.sh", Assert.Single(files).VirtualPath);
    }

    [Fact]
    public void Reads_nested_archives()
    {
        using var dir = new TempDir();
        var inner = TarGz(("deep.py", Text("eval(x)")));
        var path = dir.Combine("outer.zip");
        File.WriteAllBytes(path, Zip(("inner.tgz", inner)));

        var (files, _) = Explore(path);

        Assert.Equal(path + "!/inner.tgz!/deep.py", Assert.Single(files).VirtualPath);
    }

    [Fact]
    public void Security_depth_limit_stops_recursive_archives()
    {
        using var dir = new TempDir();
        var level = Zip(("x.ps1", Text("x")));
        for (var i = 0; i < 6; i++)
        {
            level = Zip(($"level{i}.zip", level));
        }

        var path = dir.Combine("deep.zip");
        File.WriteAllBytes(path, level);

        var (files, warnings) = Explore(path, new ArchiveOptions { Enabled = true, MaxDepth = 3 });

        Assert.Empty(files);
        Assert.Contains(warnings, w => w.Kind == ArchiveWarningKind.DepthLimit);
    }

    [Fact]
    public void Security_path_traversal_entries_are_normalised_and_never_written()
    {
        using var dir = new TempDir();
        var sub = Directory.CreateDirectory(dir.Combine("sub")).FullName;
        var path = Path.Combine(sub, "evil.zip");
        File.WriteAllBytes(path, Zip(("../../evil.sh", Text("echo pwned")), ("/etc/abs.sh", Text("echo")), ("C:\\win\\x.ps1", Text("x"))));

        var (files, _) = Explore(path);

        Assert.Equal(
            [path + "!/etc/abs.sh", path + "!/evil.sh", path + "!/win/x.ps1"],
            files.Select(f => f.VirtualPath).Order(StringComparer.Ordinal));
        Assert.False(File.Exists(dir.Combine("evil.sh")));
        Assert.Single(Directory.GetFiles(dir.Path, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void Security_compression_ratio_bomb_is_rejected()
    {
        using var dir = new TempDir();
        var path = dir.Combine("bomb.zip");
        File.WriteAllBytes(path, Zip(("payload.tar", new byte[20 * 1024 * 1024])));

        var (files, warnings) = Explore(path, new ArchiveOptions { Enabled = true, MaxNestedArchiveBytes = 1L << 30, MaxCompressionRatio = 100 });

        Assert.Empty(files);
        Assert.Contains(warnings, w => w.Kind == ArchiveWarningKind.CompressionRatio);
    }

    [Fact]
    public void Security_total_uncompressed_budget_is_enforced()
    {
        using var dir = new TempDir();
        var path = dir.Combine("many.zip");
        var chunk = Text(string.Concat(Enumerable.Range(0, 30_000).Select(i => $"{i:x}\n")));
        File.WriteAllBytes(path, Zip([.. Enumerable.Range(0, 10).Select(i => ($"s{i}.sh", chunk))]));

        var (files, warnings) = Explore(path, new ArchiveOptions { Enabled = true, MaxTotalUncompressedBytes = chunk.Length * 3L });

        Assert.True(files.Count <= 3);
        Assert.Contains(warnings, w => w.Kind == ArchiveWarningKind.TotalSizeLimit);
    }

    [Fact]
    public void Security_entry_count_limit_is_enforced()
    {
        using var dir = new TempDir();
        var path = dir.Combine("flood.zip");
        File.WriteAllBytes(path, Zip([.. Enumerable.Range(0, 50).Select(i => ($"s{i}.sh", Text("echo")))]));

        var (files, warnings) = Explore(path, new ArchiveOptions { Enabled = true, MaxEntries = 10 });

        Assert.Equal(10, files.Count);
        Assert.Contains(warnings, w => w.Kind == ArchiveWarningKind.EntryLimit);
    }

    [Fact]
    public void Security_oversized_script_entry_is_skipped()
    {
        using var dir = new TempDir();
        var path = dir.Combine("big.zip");
        File.WriteAllBytes(path, Zip(("big.ps1", new byte[(int)MaxScript + 10]), ("ok.ps1", Text("x"))));

        var (files, _) = Explore(path);

        Assert.Equal(path + "!/ok.ps1", Assert.Single(files).VirtualPath);
    }

    [Fact]
    public void Security_symlink_entries_are_ignored()
    {
        using var dir = new TempDir();
        var path = dir.Combine("links.tar");
        using (var fs = File.Create(path))
        using (var tar = new TarWriter(fs, TarEntryFormat.Pax))
        {
            tar.WriteEntry(new PaxTarEntry(TarEntryType.SymbolicLink, "passwd.sh") { LinkName = "/etc/passwd" });
            tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, "ok.sh") { DataStream = new MemoryStream(Text("echo")) });
        }

        var (files, _) = Explore(path);

        Assert.Equal(path + "!/ok.sh", Assert.Single(files).VirtualPath);
    }

    [Fact]
    public void Security_corrupt_archive_produces_warning_not_exception()
    {
        using var dir = new TempDir();
        var path = dir.Combine("broken.zip");
        var bytes = new byte[4096];
        new Random(42).NextBytes(bytes);
        File.WriteAllBytes(path, bytes);

        var (files, warnings) = Explore(path);

        Assert.Empty(files);
        Assert.Contains(warnings, w => w.Kind == ArchiveWarningKind.Unreadable);
    }

    [Theory]
    [InlineData("a/../../b.sh", "a.zip", "a/b.sh")]
    [InlineData("./x/./y.py", "a.zip", "x/y.py")]
    [InlineData("..\\..\\w.ps1", "a.zip", "w.ps1")]
    [InlineData(null, "script.sh.gz", "script.sh")]
    [InlineData("", "pack.tgz", "pack.tar")]
    [InlineData("../..", "a.zip", "_")]
    public void Entry_names_are_normalised(string? key, string archive, string expected) =>
        Assert.Equal(expected, ArchiveExplorer.NormalizeEntryName(key, archive));
}
