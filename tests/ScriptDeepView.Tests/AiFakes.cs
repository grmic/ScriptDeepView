using System.Net;
using System.Text;
using ScriptDeepView.AI;

namespace ScriptDeepView.Tests;

/// <summary>Gestionnaire HTTP simulé : enregistre les requêtes et renvoie la réponse fournie.</summary>
internal sealed class FakeHandler(Func<HttpRequestMessage, string?, HttpResponseMessage> respond) : HttpMessageHandler
{
    public List<(HttpRequestMessage Request, string? Body)> Requests { get; } = [];

    public static FakeHandler Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new((_, _) => new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") });

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add((request, body));
        return respond(request, body);
    }
}

/// <summary>Fournisseur simulé : renvoie des réponses prédéfinies et garde les requêtes.</summary>
internal sealed class FakeLlmProvider(params string[] responses) : ILlmProvider
{
    private int _next;

    public List<LlmRequest> Requests { get; } = [];

    public Func<LlmRequest, string>? Respond { get; init; }

    public bool Fail { get; init; }

    public string Id => "fake";

    public string DisplayName => "Fake";

    public bool IsLocal => true;

    public Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);

    public Task<IReadOnlyList<LlmModelInfo>> ListModelsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<LlmModelInfo>>([new LlmModelInfo("m")]);

    public Task<LlmCompletion> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default)
    {
        Requests.Add(request);
        if (Fail)
        {
            throw new LlmException("service arrêté");
        }

        var text = Respond?.Invoke(request) ?? responses[Math.Min(_next++, responses.Length - 1)];
        return Task.FromResult(new LlmCompletion(text, 10, 20, TimeSpan.FromMilliseconds(5)));
    }
}

internal static class AiSamples
{
    public const string Valid = """
        {"summary":"Copie des fichiers de sauvegarde.","risk":"medium",
         "findings":[{"category":"bug","severity":"low","line":2,"title":"Variable non citée","explanation":"Espaces.","fix":"Citer."}],
         "reviews":[{"ruleId":"SDV-PY-003","line":2,"verdict":"confirmed","explanation":"Injection possible."}]}
        """;
}
