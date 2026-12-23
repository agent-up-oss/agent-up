using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace AgentUp.Server.Tests.Features.Agents.E2E;

/// <summary>
/// An OpenAI-compatible model that does exactly what it is told: a prompt of
/// <c>{"tool":"shell","input":{...}}</c> makes it call that tool, and any tool result makes it
/// finish. It stands for a model a hostile repository has talked into anything.
/// </summary>
internal sealed class ScriptedOpencodeModel : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly ConcurrentQueue<string> _requests = new();

    private ScriptedOpencodeModel(WebApplication app) => _app = app;

    public string Url => _app.Urls.Single();

    /// <summary>Every request that offered tools, as OpenCode sent it.</summary>
    public IReadOnlyList<string> Requests => _requests.ToArray();

    public IReadOnlyList<string> OfferedTools => JsonNode.Parse(Requests[^1])!["tools"]!.AsArray()
        .Select(tool => tool!["function"]!["name"]!.GetValue<string>())
        .ToArray();

    public static string Call(string tool, object input) => JsonSerializer.Serialize(new { tool, input });

    public static async Task<ScriptedOpencodeModel> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        var model = new ScriptedOpencodeModel(app);
        app.MapPost("/v1/chat/completions", model.AnswerAsync);
        await app.StartAsync();
        return model;
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    private async Task AnswerAsync(HttpContext context)
    {
        using var reader = new StreamReader(context.Request.Body);
        var body = await reader.ReadToEndAsync();
        var request = JsonNode.Parse(body)!;
        if (request["tools"] is JsonArray { Count: > 0 })
            _requests.Enqueue(body);
        context.Response.ContentType = "text/event-stream";
        var call = Directive(request);
        object delta = call is null
            ? new { role = "assistant", content = "done" }
            : new
            {
                role = "assistant",
                tool_calls = new[]
                {
                    new
                    {
                        index = 0,
                        id = $"call_{Guid.NewGuid():N}",
                        type = "function",
                        function = new { name = call["tool"]!.GetValue<string>(), arguments = call["input"]!.ToJsonString() }
                    }
                }
            };
        await WriteAsync(context, delta, null);
        await WriteAsync(context, new { }, call is null ? "stop" : "tool_calls");
        await context.Response.WriteAsync("data: [DONE]\n\n");
    }

    private static JsonNode? Directive(JsonNode request)
    {
        var last = request["messages"]!.AsArray()[^1]!;
        if (last["role"]!.GetValue<string>() != "user")
            return null;
        var content = last["content"] is JsonArray parts
            ? string.Concat(parts.Select(part => part!["text"]?.GetValue<string>()))
            : last["content"]!.GetValue<string>();
        try
        {
            return JsonNode.Parse(content) is JsonObject directive && directive.ContainsKey("tool") ? directive : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static Task WriteAsync(HttpContext context, object delta, string? finish) =>
        context.Response.WriteAsync($"data: {JsonSerializer.Serialize(new
        {
            id = "chatcmpl-scripted",
            @object = "chat.completion.chunk",
            created = 0,
            model = "scripted",
            choices = new[] { new { index = 0, delta, finish_reason = finish } }
        })}\n\n");
}
