using System.Net;
using System.Text.Json;
using ScriptDeepView.AI;
using ScriptDeepView.AI.Hardware;
using ScriptDeepView.AI.Analysis;
using ScriptDeepView.AI.Providers;

namespace ScriptDeepView.Tests;

public class AiProviderTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static LlmRequest Request => new("qwen3.5:4b", "sys", "user", 0.1, 512, true, ScriptPromptBuilder.JsonSchema, 8192);

    [Fact]
    public async Task Ollama_lists_models_and_sends_structured_chat_request()
    {
        var handler = new FakeHandler((req, _) => req.RequestUri!.AbsolutePath switch
        {
            "/api/tags" => Ok("""{"models":[{"name":"qwen3.5:4b","size":2700000000},{"name":"llama3:8b"}]}"""),
            "/api/chat" => Ok("""{"message":{"role":"assistant","content":"{\"summary\":\"x\"}"},"prompt_eval_count":120,"eval_count":30,"done":true}"""),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        using var p = new OllamaProvider(new HttpProviderOptions { BaseUrl = "http://localhost:11434" }, handler);

        var models = await p.ListModelsAsync(Ct);
        Assert.Equal(["qwen3.5:4b", "llama3:8b"], models.Select(m => m.Id));
        Assert.Equal(2700000000, models[0].SizeBytes);

        var result = await p.CompleteAsync(Request, Ct);
        Assert.Equal("{\"summary\":\"x\"}", result.Text);
        Assert.Equal(120, result.PromptTokens);
        Assert.Equal(30, result.CompletionTokens);

        using var body = JsonDocument.Parse(handler.Requests[^1].Body!);
        var root = body.RootElement;
        Assert.False(root.GetProperty("stream").GetBoolean());
        Assert.Equal(JsonValueKind.Object, root.GetProperty("format").ValueKind);
        Assert.Equal(8192, root.GetProperty("options").GetProperty("num_ctx").GetInt32());
        Assert.Equal(512, root.GetProperty("options").GetProperty("num_predict").GetInt32());
        Assert.False(root.GetProperty("think").GetBoolean());
        Assert.Equal("system", root.GetProperty("messages")[0].GetProperty("role").GetString());
    }

    [Fact]
    public async Task Ollama_retries_without_think_when_model_does_not_support_it()
    {
        var calls = 0;
        var handler = new FakeHandler((_, body) =>
        {
            calls++;
            return body!.Contains("\"think\"", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("""{"error":"model does not support thinking"}""") }
                : Ok("""{"message":{"content":"{}"}}""");
        });
        using var p = new OllamaProvider(new HttpProviderOptions { BaseUrl = "http://127.0.0.1:11434" }, handler);
        var r = await p.CompleteAsync(Request, Ct);
        Assert.Equal("{}", r.Text);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task LmStudio_uses_openai_api_with_json_schema()
    {
        var handler = new FakeHandler((req, _) => req.RequestUri!.AbsolutePath switch
        {
            "/v1/models" => Ok("""{"data":[{"id":"qwen/qwen3.5-9b"},{"id":"text-embedding-nomic"}]}"""),
            "/v1/chat/completions" => Ok("""{"choices":[{"message":{"content":"{\"a\":1}"}}],"usage":{"prompt_tokens":5,"completion_tokens":6}}"""),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        using var p = new OpenAiCompatibleProvider(new HttpProviderOptions { BaseUrl = OpenAiCompatibleProvider.LmStudioUrl }, handler: handler);

        var models = await p.ListModelsAsync(Ct);
        Assert.Equal(["qwen/qwen3.5-9b"], models.Select(m => m.Id));

        var r = await p.CompleteAsync(Request, Ct);
        Assert.Equal("{\"a\":1}", r.Text);
        Assert.Equal(5, r.PromptTokens);
        using var body = JsonDocument.Parse(handler.Requests[^1].Body!);
        var format = body.RootElement.GetProperty("response_format");
        Assert.Equal("json_schema", format.GetProperty("type").GetString());
        Assert.Equal("object", format.GetProperty("json_schema").GetProperty("schema").GetProperty("type").GetString());
    }

    [Fact]
    public async Task LmStudio_falls_back_when_json_schema_is_rejected()
    {
        var handler = new FakeHandler((_, body) => body!.Contains("response_format", StringComparison.Ordinal)
            ? new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("{\"error\":{\"message\":\"unsupported\"}}") }
            : Ok("""{"choices":[{"message":{"content":"ok"}}]}"""));
        using var p = new OpenAiCompatibleProvider(new HttpProviderOptions { BaseUrl = "http://localhost:1234/v1" }, handler: handler);
        Assert.Equal("ok", (await p.CompleteAsync(Request, Ct)).Text);
    }

    [Fact]
    public async Task Unavailable_service_is_reported_not_thrown()
    {
        var handler = new FakeHandler((_, _) => throw new HttpRequestException("refused"));
        using var p = new OllamaProvider(new HttpProviderOptions { BaseUrl = "http://localhost:11434" }, handler);
        Assert.False(await p.IsAvailableAsync(Ct));
        var ex = await Assert.ThrowsAsync<LlmException>(() => p.CompleteAsync(Request, Ct));
        Assert.Contains("injoignable", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Embedded_engine_loads_and_only_needs_a_model()
    {
        var empty = Path.Combine(Path.GetTempPath(), "sdv-tests-" + Guid.NewGuid().ToString("N"));
        var embedded = (await Application.AiSetup.ProbeProvidersAsync(modelsDirectory: empty, ct: Ct)).Single(s => s.Id == "embedded");
        Assert.False(embedded.Available);
        Assert.True(embedded.NeedsModel, embedded.Error);
    }

    [Theory]
    [InlineData(6.0, 2.5, true)]
    [InlineData(6.0, 5.2, false)]
    [InlineData(12.0, 5.2, true)]
    public void Gpu_is_used_only_when_the_model_fits_with_its_working_memory(double gpuGiB, double modelGiB, bool fits)
    {
        const long GiB = 1024L * 1024 * 1024;
        var gpu = new ScriptDeepView.AI.Embedded.EngineDevice("Vulkan0", "RTX", (long)(gpuGiB * GiB));
        Assert.Equal(fits, gpu.Fits((long)(modelGiB * GiB)));
    }

    [Fact]
    public void Embedded_engine_reports_metal_on_apple_silicon()
    {
        var empty = Path.Combine(Path.GetTempPath(), "sdv-tests-" + Guid.NewGuid().ToString("N"));
        using var p = new ScriptDeepView.AI.Embedded.EmbeddedLlmProvider(empty, new HardwareProfile(16L << 30, 6L << 30, Accelerator.Metal, 8, "Apple M3"));
        Assert.Contains("Apple M3", p.DescribeDevice(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Http_errors_carry_the_service_message()
    {
        using var p = new OllamaProvider(new HttpProviderOptions { BaseUrl = "http://localhost:11434" }, FakeHandler.Json("""{"error":"model 'x' not found"}""", HttpStatusCode.NotFound));
        var ex = await Assert.ThrowsAsync<LlmException>(() => p.CompleteAsync(Request, Ct));
        Assert.Contains("404", ex.Message, StringComparison.Ordinal);
        Assert.Contains("not found", ex.Message, StringComparison.Ordinal);
    }

    private static HttpResponseMessage Ok(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json) };
}
