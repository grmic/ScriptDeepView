using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ScriptDeepView.Application.Updates;
using ScriptDeepView.Desktop.Services;
using ScriptDeepView.Desktop.ViewModels;

namespace ScriptDeepView.Tests;

/// <summary>Recherche de mise à jour : comparaison des versions, choix du fichier, empreinte et hôtes.</summary>
public class UpdateTests
{
    private static readonly byte[] Content = Encoding.UTF8.GetBytes("contenu de la nouvelle version");
    private const string Base = "https://github.com/grmic/ScriptDeepView/releases/download/v9.9.9/";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Release(string version, string runtime, string? url = null, bool sums = true)
    {
        var name = $"ScriptDeepView-{version}-{runtime}" + (runtime == "linux-x64" ? ".tar.gz" : ".zip");
        object[] assets =
        [
            new { name = $"sdv-{version}-{runtime}.zip", size = 5, browser_download_url = Base + "sdv.zip" },
            new { name, size = Content.Length, browser_download_url = url ?? Base + name },
            .. sums ? [new { name = "SHA256SUMS.txt", size = 90, browser_download_url = Base + "SHA256SUMS.txt" }] : Array.Empty<object>(),
        ];
        return JsonSerializer.Serialize(new { tag_name = "v" + version, body = "## Nouveautés\r\n- **Menu Fichier** : sauvegarde\u001b[31m et `chargement`.", assets });
    }

    private static FakeHandler Handler(string release, string? hash = null, Func<HttpResponseMessage>? file = null) => new((request, _) =>
    {
        var url = request.RequestUri!.AbsoluteUri;
        if (url.Contains("api.github.com", StringComparison.Ordinal))
        {
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(release) };
        }

        if (url.EndsWith("SHA256SUMS.txt", StringComparison.Ordinal))
        {
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"{new string('0', 64)}  sdv.zip\n{hash ?? Convert.ToHexStringLower(SHA256.HashData(Content))}  ScriptDeepView-9.9.9-win-x64.zip\n") };
        }

        return file?.Invoke() ?? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Content) };
    });

    internal static UpdateService Service(string version) => new(Handler(Release(version, "win-x64")), "0.7.0", "win-x64");

    [Theory]
    [InlineData("0.7.0", "0.7.0", false)]
    [InlineData("0.7.0", "0.6.9", false)]
    [InlineData("0.7.0", "0.10.0", true)]
    [InlineData("0.7.0-beta.1", "0.7.1", true)]
    public async Task Only_a_newer_version_is_offered(string current, string published, bool offered)
    {
        using var service = new UpdateService(Handler(Release(published, "win-x64")), current, "win-x64");
        Assert.Equal(offered, await service.CheckAsync(Ct) is not null);
    }

    [Fact]
    public async Task Notes_are_plain_text_and_the_request_carries_no_user_data()
    {
        var handler = Handler(Release("9.9.9", "win-x64"));
        using var service = new UpdateService(handler, "0.7.0", "win-x64");
        var update = await service.CheckAsync(Ct);
        Assert.Equal("Nouveautés\n- Menu Fichier : sauvegarde[31m et chargement.", update!.Notes);
        var request = Assert.Single(handler.Requests).Request;
        Assert.Equal("https://api.github.com/repos/grmic/ScriptDeepView/releases/latest", request.RequestUri!.AbsoluteUri);
        Assert.Equal("ScriptDeepView/0.7.0", request.Headers.UserAgent.ToString());
    }

    [Theory]
    [InlineData("win-x64", null, true, true)]
    [InlineData("osx-arm64", null, true, true)]
    [InlineData("linux-x64", null, true, true)]
    [InlineData("win-x64", null, false, false)]
    [InlineData("win-x64", "https://example.org/x.zip", true, false)]
    [InlineData("win-x64", "http://github.com/x.zip", true, false)]
    public async Task The_file_for_this_system_needs_checksums_and_a_github_host(string runtime, string? url, bool sums, bool found)
    {
        using var service = new UpdateService(Handler(Release("9.9.9", runtime, url, sums)), "0.7.0", runtime);
        Assert.Equal(found, (await service.CheckAsync(Ct))!.Asset is not null);
    }

    [Fact]
    public async Task Download_is_verified_and_never_leaves_a_refused_file()
    {
        using var dir = new TempDir();
        var target = dir.Combine("nouveau.zip");
        using (var good = Service("9.9.9"))
        {
            await good.DownloadAsync((await good.CheckAsync(Ct))!.Asset!, target, ct: Ct);
        }

        Assert.Equal(Content, await File.ReadAllBytesAsync(target, Ct));
        File.Delete(target);

        using var bad = new UpdateService(Handler(Release("9.9.9", "win-x64"), new string('a', 64)), "0.7.0", "win-x64");
        var asset = (await bad.CheckAsync(Ct))!.Asset!;
        await Assert.ThrowsAsync<InvalidDataException>(() => bad.DownloadAsync(asset, target, ct: Ct));
        Assert.Empty(Directory.GetFiles(dir.Path));
    }

    [Fact]
    public async Task Security_redirect_to_another_host_is_refused()
    {
        using var dir = new TempDir();
        using var service = new UpdateService(
            Handler(Release("9.9.9", "win-x64"), file: () =>
            {
                var r = new HttpResponseMessage(HttpStatusCode.Found);
                r.Headers.Location = new Uri("https://github.com.example.org/x.zip");
                return r;
            }),
            "0.7.0",
            "win-x64");
        var asset = (await service.CheckAsync(Ct))!.Asset!;
        await Assert.ThrowsAsync<InvalidDataException>(() => service.DownloadAsync(asset, dir.Combine("x.zip"), ct: Ct));
        Assert.Empty(Directory.GetFiles(dir.Path));
    }

    [Fact]
    public async Task Window_downloads_then_opens_the_folder()
    {
        using var dir = new TempDir();
        var dialogs = new NullDialogService { SavePath = dir.Combine("nouveau.zip") };
        using var vm = new UpdateViewModel(dialogs, Service("9.9.9"));
        await vm.CheckAsync();
        Assert.True(vm.CanDownload);
        await vm.DownloadCommand.ExecuteAsync(null);
        Assert.False(vm.StatusIsError, vm.StatusMessage);
        Assert.Equal("ScriptDeepView-9.9.9-win-x64.zip", dialogs.SuggestedName);
        Assert.True(vm.IsDownloaded);
        await vm.OpenFolderCommand.ExecuteAsync(null);
        Assert.Equal(dir.Path, dialogs.OpenedFolder);

        using var none = new UpdateViewModel(dialogs, Service("0.7.0"));
        await none.CheckAsync();
        Assert.False(none.HasUpdate);
        Assert.False(none.StatusIsError);
    }
}
