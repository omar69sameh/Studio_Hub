using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StudioHub;

internal sealed class OllamaIncompleteException(string message) : InvalidOperationException(message);

internal static class OllamaChat
{
    private const string Model = "qwen3.5:4b";
    private static int warmupStarted;
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly HttpClient Client = new(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
    {
        BaseAddress = new Uri("http://127.0.0.1:11434/"),
        Timeout = TimeSpan.FromMinutes(5)
    };

    /// <summary>
    /// Pre-loads the model into Ollama memory in the background so the first brief summary or chat is faster.
    /// </summary>
    internal static void WarmupInBackground()
    {
        if (Interlocked.Exchange(ref warmupStarted, 1) != 0)
            return;

        _ = Task.Run(async () =>
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                await Client.PostAsJsonAsync("api/generate", new { model = Model, keep_alive = "30s", options = new { num_ctx = 8192 } }, cts.Token)
                    .ConfigureAwait(false);
            }
            catch
            {
                // Ollama is optional; ignore warmup failures if the service or model is unavailable.
            }
        });
    }

    internal static async Task<string> RequestAsync(JsonElement schema, string instructions, string text, byte[][]? pictures,
        int maxTokens, CancellationToken cancellationToken, bool compactPages = false)
    {
        int contextSize = pictures is { Length: > 0 } || text.Length > 10_000 ? 16384 : 8192;
        // Reserve space for output and visual tokens. Large scans and multilingual prompts retain the larger context.
        if (compactPages && pictures is { Length: > 0 and <= 3 } && text.Length <= 6000 && text.Count(c => c > 127) < 250)
            contextSize = 8192;
        var request = new
        {
            model = Model,
            keep_alive = "30s",
            stream = false,
            think = false,
            format = schema,
            options = new { temperature = 0, num_ctx = contextSize, num_predict = maxTokens },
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
        return reply.Message.Content;
    }

    private sealed record RequestMessage(string Role, string Content,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] byte[][]? Images = null);
    private sealed record ChatResponse(bool Done, [property: JsonPropertyName("done_reason")] string? DoneReason, ChatMessage? Message);
    private sealed record ChatMessage(string Content);
}
