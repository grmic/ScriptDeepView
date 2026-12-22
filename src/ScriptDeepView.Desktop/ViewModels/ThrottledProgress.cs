namespace ScriptDeepView.Desktop.ViewModels;

/// <summary>
/// Avancement limité en fréquence : le travail en arrière-plan publie autant qu'il veut, l'interface ne reçoit que la
/// dernière valeur, au plus toutes les <c>interval</c>, sur le contexte de synchronisation de la création (thread d'interface).
/// </summary>
public sealed class ThrottledProgress<T> : IProgress<T>, IDisposable
    where T : class
{
    private readonly Action<T> _apply;
    private readonly PeriodicTimer _timer;
    private readonly Task _loop;
    private T? _latest;

    public ThrottledProgress(Action<T> apply, TimeSpan interval)
    {
        _apply = apply;
        _timer = new PeriodicTimer(interval);
        _loop = LoopAsync();
    }

    public void Report(T value) => Interlocked.Exchange(ref _latest, value);

    /// <summary>Applique la dernière valeur reçue (à appeler à la fin du travail).</summary>
    public void Flush()
    {
        if (Interlocked.Exchange(ref _latest, null) is { } value)
        {
            _apply(value);
        }
    }

    private async Task LoopAsync()
    {
        try
        {
            // Les continuations reprennent sur le contexte d'origine (thread d'interface).
            while (await _timer.WaitForNextTickAsync().ConfigureAwait(true))
            {
                Flush();
            }
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public void Dispose()
    {
        _timer.Dispose();
        Flush();
        _ = _loop;
    }
}
