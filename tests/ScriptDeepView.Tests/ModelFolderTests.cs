using ScriptDeepView.AI.Models;
using ScriptDeepView.Application.Settings;
using ScriptDeepView.Desktop.Services;
using ScriptDeepView.Desktop.ViewModels;

namespace ScriptDeepView.Tests;

/// <summary>Choix du dossier des modèles d'IA et déplacement des modèles téléchargés.</summary>
public class ModelFolderTests
{
    private static readonly CatalogModel First = ModelCatalog.Models[0];
    private static readonly CatalogModel Second = ModelCatalog.Models[1];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Folder(TempDir dir, string name) => Directory.CreateDirectory(dir.Combine(name)).FullName;

    private static void Install(CatalogModel model, string folder, string content = "gguf")
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(ModelDownloader.PathFor(model, folder), content);
    }

    private static AiViewModel NewAi(AppEnvironment env, NullDialogService dialogs, bool scanning = false, bool chatting = false) =>
        new(env, dialogs, new DesktopTests.FixedProbe(), () => false) { IsScanRunning = () => scanning, HasOpenChats = () => chatting };

    [Fact]
    public async Task Changing_folder_moves_catalog_models_and_is_saved()
    {
        using var dir = new TempDir();
        var env = DesktopTests.NewEnvironment(dir);
        var original = env.ModelsDirectory;
        Install(First, original);
        File.WriteAllText(Path.Combine(original, "perso.gguf"), "x");
        var target = Folder(dir, "autre");
        var ai = NewAi(env, new NullDialogService { ConfirmResult = true, Folders = [target + Path.DirectorySeparatorChar] });

        await ai.ChangeModelsDirectoryCommand.ExecuteAsync(null);

        Assert.False(ai.StatusIsError, ai.StatusMessage);
        Assert.Equal(target, ai.ModelsDirectory);
        Assert.True(ai.HasCustomModelsDirectory);
        Assert.True(File.Exists(ModelDownloader.PathFor(First, target)));
        Assert.Equal(["perso.gguf"], Directory.EnumerateFileSystemEntries(original).Select(Path.GetFileName));
        Assert.True(ai.Catalog[0].Installed);
        Assert.False(ai.IsDownloading);
        Assert.Equal(target, AppSettingsStore.Load(env.SettingsPath).Ai.ModelsPath);
        Assert.Equal(target, new SettingsViewModel(env, new DesktopTests.FixedProbe()).ModelsDirectory);

        // Retour au dossier d'origine : le réglage disparaît.
        await ai.UseDefaultModelsDirectoryCommand.ExecuteAsync(null);
        Assert.Equal(original, ai.ModelsDirectory);
        Assert.False(ai.HasCustomModelsDirectory);
        Assert.True(File.Exists(ModelDownloader.PathFor(First, original)));
        Assert.Null(AppSettingsStore.Load(env.SettingsPath).Ai.ModelsPath);
    }

    [Fact]
    public async Task Refusing_the_move_keeps_the_models_in_place()
    {
        using var dir = new TempDir();
        var env = DesktopTests.NewEnvironment(dir);
        var original = env.ModelsDirectory;
        Install(First, original);
        var target = Folder(dir, "autre");
        var ai = NewAi(env, new NullDialogService { Folders = [target] });

        await ai.ChangeModelsDirectoryCommand.ExecuteAsync(null);

        Assert.Equal(target, ai.ModelsDirectory);
        Assert.True(File.Exists(ModelDownloader.PathFor(First, original)));
        Assert.Empty(Directory.EnumerateFileSystemEntries(target));
        Assert.False(ai.Catalog[0].Installed);
        Assert.Contains(original, ai.StatusMessage, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Folder_cannot_change_while_a_model_may_be_in_use(bool scanning, bool chatting)
    {
        using var dir = new TempDir();
        var env = DesktopTests.NewEnvironment(dir);
        var original = env.ModelsDirectory;
        var ai = NewAi(env, new NullDialogService { ConfirmResult = true, Folders = [Folder(dir, "autre")] }, scanning, chatting);

        await ai.ChangeModelsDirectoryCommand.ExecuteAsync(null);

        Assert.True(ai.StatusIsError);
        Assert.Equal(original, ai.ModelsDirectory);
    }

    [Fact]
    public async Task Synced_folder_needs_a_confirmation_and_a_missing_one_is_refused()
    {
        using var dir = new TempDir();
        var env = DesktopTests.NewEnvironment(dir);
        var original = env.ModelsDirectory;
        await NewAi(env, new NullDialogService { Folders = [Folder(dir, "kDrive")] }).ChangeModelsDirectoryCommand.ExecuteAsync(null);
        Assert.Equal(original, env.ModelsDirectory);

        var ai = NewAi(env, new NullDialogService { ConfirmResult = true, Folders = [dir.Combine("absent")] });
        await ai.ChangeModelsDirectoryCommand.ExecuteAsync(null);
        Assert.True(ai.StatusIsError);
        Assert.Equal(original, env.ModelsDirectory);
    }

    /// <summary>Disque débranché : le dossier n'est pas recréé, et rien n'est téléchargé.</summary>
    [Fact]
    public async Task Download_is_refused_when_the_chosen_folder_is_missing()
    {
        using var dir = new TempDir();
        var env = DesktopTests.NewEnvironment(dir);
        var target = Folder(dir, "disque");
        env.SetModelsDirectory(target);
        Directory.Delete(target);
        var ai = NewAi(env, new NullDialogService { ConfirmResult = true });

        Assert.Contains(target, ai.ModelsDirectoryWarning, StringComparison.Ordinal);
        await ai.DownloadCommand.ExecuteAsync(ai.Catalog[0]);
        Assert.True(ai.StatusIsError);
        Assert.False(Directory.Exists(target));
    }

    [Fact]
    public async Task Failed_activation_puts_the_models_back()
    {
        using var dir = new TempDir();
        var source = Folder(dir, "a");
        var target = Folder(dir, "b");
        Install(First, source);
        Install(Second, source);

        await Assert.ThrowsAsync<IOException>(() => ModelFolder.MoveAsync([First, Second], source, target, () => throw new IOException("non"), ct: Ct));

        Assert.Equal(2, ModelFolder.Movable(source, target).Count);
        Assert.Empty(Directory.EnumerateFileSystemEntries(target));
    }

    /// <summary>Vers un autre disque : copie, bascule, puis suppression ; annulation et échec sans trace.</summary>
    [Fact]
    public async Task Moving_to_another_volume_copies_then_deletes()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() && Directory.Exists("/dev/shm"), "Second volume disponible sous Linux seulement.");
        using var dir = new TempDir();
        var source = Folder(dir, "a");
        Install(First, source, "contenu");
        var target = Directory.CreateDirectory("/dev/shm/sdv-" + Guid.NewGuid().ToString("N")).FullName;
        try
        {
            using var cancelled = new CancellationTokenSource();
            await cancelled.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ModelFolder.MoveAsync([First], source, target, () => { }, ct: cancelled.Token));
            await Assert.ThrowsAsync<IOException>(() => ModelFolder.MoveAsync([First], source, target, () => throw new IOException("non"), ct: Ct));
            Assert.Empty(Directory.EnumerateFileSystemEntries(target));

            var bothPresent = false;
            var left = await ModelFolder.MoveAsync(
                [First],
                source,
                target,
                () => bothPresent = File.Exists(ModelDownloader.PathFor(First, source)) && File.Exists(ModelDownloader.PathFor(First, target)),
                ct: Ct);

            Assert.True(bothPresent);
            Assert.Empty(left);
            Assert.Empty(Directory.EnumerateFileSystemEntries(source));
            Assert.Equal("contenu", await File.ReadAllTextAsync(ModelDownloader.PathFor(First, target), Ct));
        }
        finally
        {
            Directory.Delete(target, recursive: true);
        }
    }

    [Fact]
    public void Relative_folder_in_the_settings_file_is_ignored()
    {
        using var dir = new TempDir();
        Assert.Null(AppSettingsStore.Load(dir.Write("s.json", """{"ai":{"modelsPath":"modeles"}}""")).Ai.ModelsPath);
    }
}
