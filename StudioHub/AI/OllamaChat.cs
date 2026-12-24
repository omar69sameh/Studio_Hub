using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StudioHub;

internal sealed class OllamaIncompleteException(string message) : InvalidOperationException(message);

internal static class OllamaChat
{
    // Changing context between batches forces Ollama to reload the same model.
    private const int ContextSize = 16384;
    private const string Model = "qwen3.5:4b";
    private static long lastLoad;
    // A single inference at a time avoids parallel context allocations on a design PC.
    private static readonly SemaphoreSlim Inference = new(1, 1);
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly HttpClient Client = new(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
    {
        BaseAddress = new Uri("http://127.0.0.1:11434/"),
        Timeout = TimeSpan.FromMinutes(5)
    };

    /// <summary>
    /// Pre-loads the model into Ollama memory in the background so the first brief summary or chat is faster.
    /// </summary>
    internal static void WarmupInBackground() => _ = Task.Run(PreloadAsync);

    // One best-effort local load. Intake can retry after expiry or a failed startup.
    internal static async Task PreloadAsync()
    {
        if (!Inference.Wait(0)) return;
        try
        {
            if (lastLoad != 0 && Environment.TickCount64 - lastLoad < 25_000) return;
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            using var response = await Client.PostAsJsonAsync("api/generate",
                new { model = Model, keep_alive = "30s", options = new { num_ctx = ContextSize } }, cts.Token)
                .ConfigureAwait(false);
            if (response.IsSuccessStatusCode) lastLoad = Environment.TickCount64;
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException)
        {
            // User-initiated analysis reports connectivity errors and can retry.
        }
        finally { Inference.Release(); }
    }

    internal static async Task<string> RequestAsync(JsonElement schema, string instructions, string text, byte[][]? pictures,
        int maxTokens, CancellationToken cancellationToken)
    {
        await Inference.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await RunLocalAsync(schema, instructions, text, pictures, maxTokens, cancellationToken)
                .ConfigureAwait(false);
        }
        finally { Inference.Release(); }
    }

    private static async Task<string> RunLocalAsync(JsonElement schema, string instructions, string text, byte[][]? pictures,
        int maxTokens, CancellationToken cancellationToken)
    {
        var request = new
        {
            model = Model,
            keep_alive = "30s",
            stream = false,
            think = false,
            format = schema,
            options = new { temperature = 0, num_ctx = ContextSize, num_predict = maxTokens },
            messages = new[] { new RequestMessage("system", instructions), new RequestMessage("user", text, pictures) }
        };
        using var response = await Client.PostAsJsonAsync("api/chat", request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new InvalidOperationException($"Ollama cannot find {Model}. Finish downloading it and try again.");
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"Ollama could not process the brief (HTTP {(int)response.StatusCode}).");

        var reply = await response.Content.ReadFromJsonAsync<ChatResponse>(JsonOptions, cancellationToken).ConfigureAwait(false);
        if (reply?.Done != true || reply.DoneReason == "length" || string.IsNullOrWhiteSpace(reply.Message?.Content))
            throw new OllamaIncompleteException("Ollama returned an incomplete result.");
        lastLoad = Environment.TickCount64;
        return reply.Message.Content;
    }

    private sealed record RequestMessage(string Role, string Content,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] byte[][]? Images = null);
    private sealed record ChatResponse(bool Done, [property: JsonPropertyName("done_reason")] string? DoneReason, ChatMessage? Message);
    private sealed record ChatMessage(string Content);
}
