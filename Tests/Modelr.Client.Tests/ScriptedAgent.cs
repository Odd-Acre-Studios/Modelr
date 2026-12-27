using System.Net;
using System.Text.Json;
using Modelr.Core.Api;

namespace Modelr.Client.Tests;

/// <summary>An agent that answers what a test says, for what the real one only does now and then, such as updating itself.</summary>
/// <param name="answers">By request, such as "GET /status": in order, the last again from then on. A number is an error with that status.</param>
internal sealed class ScriptedAgent : IDisposable
{
    private readonly HttpListener _listener;

    public ScriptedAgent(params (string Request, object[] Answers)[] answers)
    {
        (_listener, int port) = LocalSite.Start();
        Client = new AgentClient(port);
        _ = AnswerAsync(answers.ToDictionary(a => a.Request, a => new Queue<object>(a.Answers)));
    }

    public AgentClient Client { get; }

    public void Dispose()
    {
        Client.Dispose();
        _listener.Close();
    }

    private async Task AnswerAsync(Dictionary<string, Queue<object>> answers)
    {
        try
        {
            while (true)
            {
                HttpListenerContext http = await _listener.GetContextAsync();
                await http.Request.InputStream.CopyToAsync(Stream.Null);
                Queue<object> left = answers[$"{http.Request.HttpMethod} {http.Request.Url!.AbsolutePath}"];
                object answer = left.Count > 1 ? left.Dequeue() : left.Peek();
                (int status, object? body) = answer switch
                {
                    int code => (code, null),
                    ApiProblem => (409, answer),
                    _ => (200, answer),
                };
                http.Response.StatusCode = status;
                if (body is not null)
                    http.Response.OutputStream.Write(JsonSerializer.SerializeToUtf8Bytes(body, body.GetType(), ApiJson.Options));
                http.Response.Close();
            }
        }
        catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException)
        {
            // Closed.
        }
    }
}
