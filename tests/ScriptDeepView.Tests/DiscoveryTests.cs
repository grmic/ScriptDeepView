using ScriptDeepView.Core.Discovery;

namespace ScriptDeepView.Tests;

public class DiscoveryTests
{
    private static async Task<List<string>> Discover(DiscoveryOptions options)
    {
        var list = new List<string>();
        await foreach (var f in new ScriptDiscovery(options).DiscoverAsync(TestContext.Current.CancellationToken))
        {
            list.Add(Path.GetFileName(f.FullPath));
        }

        list.Sort(StringComparer.Ordinal);
        return list;
    }

    private static TempDir Tree()
    {
        var dir = new TempDir();
        dir.Write("root.ps1", "Write-Host 0");
        dir.Write("l1/one.sh", "echo 1");
        dir.Write("l1/l2/two.py", "print(2)");
        dir.Write("l1/l2/l3/three.js", "console.log(3)");
        dir.Write("node_modules/dep.js", "x");
        dir.Write("notes.txt", "texte");
        dir.Write("tool", "#!/bin/sh\necho");
        dir.Write("empty.sh", string.Empty);
        dir.Write("lib/app.min.js", "x");
        return dir;
    }

    [Fact]
    public async Task Finds_text_files_that_start_with_a_shebang()
    {
        using var dir = new TempDir();
        dir.Write("payload.txt", "#!/bin/bash\nATTACKMODE HID STORAGE\n");
        dir.Write("bom.txt", "\uFEFF#!/usr/bin/env python3\nprint(1)\n");
        dir.Write("notes.txt", "import os\nprint(os.name)\n");
        var files = await Discover(new DiscoveryOptions { Roots = [dir.Path] });
        Assert.Equal(["bom.txt", "payload.txt"], files);
    }

    [Fact]
    public async Task Finds_scripts_and_skips_default_excludes()
    {
        using var dir = Tree();
        var files = await Discover(new DiscoveryOptions { Roots = [dir.Path], ExcludePatterns = ["**/*.min.js"] });
        Assert.Equal(["one.sh", "root.ps1", "three.js", "tool", "two.py"], files);
    }

    [Theory]
    [InlineData(true, new[] { "Program.cs", "deploy.sh", "main.rs", "target.py" })]
    [InlineData(false, new[] { "App.g.cs", "Program.cs", "build.rs", "copy.ps1", "deploy.sh", "main.rs", "target.py" })]
    public async Task Skips_build_output_only_next_to_a_project(bool skip, string[] expected)
    {
        using var dir = new TempDir();
        dir.Write("app/App.csproj", "<Project />");
        dir.Write("app/Program.cs", "x");
        dir.Write("app/obj/App.g.cs", "x");
        dir.Write("app/bin/copy.ps1", "x");
        dir.Write("crate/Cargo.toml", "[package]");
        dir.Write("crate/src/main.rs", "x");
        dir.Write("crate/target/debug/build.rs", "x");
        dir.Write("home/bin/deploy.sh", "x");
        dir.Write("home/target/target.py", "x");
        var files = await Discover(new DiscoveryOptions { Roots = [dir.Path], SkipBuildOutput = skip });
        Assert.Equal(expected, files);
    }

    [Theory]
    [InlineData(0, new[] { "root.ps1", "tool" })]
    [InlineData(1, new[] { "app.min.js", "one.sh", "root.ps1", "tool" })]
    [InlineData(2, new[] { "app.min.js", "one.sh", "root.ps1", "tool", "two.py" })]
    public async Task Respects_max_depth(int depth, string[] expected)
    {
        using var dir = Tree();
        var files = await Discover(new DiscoveryOptions { Roots = [dir.Path], MaxDepth = depth });
        Assert.Equal(expected, files);
    }

    [Fact]
    public async Task Root_depth_overrides_default()
    {
        using var dir = Tree();
        var files = await Discover(new DiscoveryOptions
        {
            Roots = [new ScanRoot(dir.Combine("l1"), 0)],
            MaxDepth = 10,
        });
        Assert.Equal(["one.sh"], files);
    }

    [Fact]
    public async Task Overlapping_roots_do_not_duplicate_files()
    {
        using var dir = Tree();
        var files = await Discover(new DiscoveryOptions { Roots = [dir.Path, dir.Combine("l1"), dir.Combine("l1/one.sh")] });
        Assert.Single(files, f => f == "one.sh");
    }

    [Fact]
    public async Task Extensionless_files_can_be_disabled()
    {
        using var dir = Tree();
        var files = await Discover(new DiscoveryOptions { Roots = [dir.Path], IncludeExtensionlessFiles = false });
        Assert.DoesNotContain("tool", files);
    }

    [Fact]
    public async Task Oversized_files_are_skipped()
    {
        using var dir = new TempDir();
        dir.Write("big.ps1", new string('x', 2000));
        dir.Write("small.ps1", "x");
        var files = await Discover(new DiscoveryOptions { Roots = [dir.Path], MaxFileSizeBytes = 1000 });
        Assert.Equal(["small.ps1"], files);
    }

    [Fact]
    public async Task Missing_root_is_counted_not_thrown()
    {
        var discovery = new ScriptDiscovery(new DiscoveryOptions { Roots = ["/chemin/qui/n/existe/pas"] });
        await foreach (var _ in discovery.DiscoverAsync(TestContext.Current.CancellationToken))
        {
        }

        Assert.Equal(1, discovery.InaccessibleCount);
    }
}
