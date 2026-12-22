namespace ScriptDeepView.AI;

/// <summary>Fournisseur inactif utilisé tant qu'aucune IA n'est configurée : l'analyse reste purement statique.</summary>
public sealed class NullLlmProvider : ILlmProvider
{
    public static NullLlmProvider Instance { get; } = new();

    public string Id => "none";

    public string DisplayName => "—";

    public bool IsLocal => true;

    public Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);

    public Task<IReadOnlyList<LlmModelInfo>> ListModelsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<LlmModelInfo>>([]);

    public Task<LlmCompletion> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Aucun fournisseur d'IA n'est configuré.");
}
