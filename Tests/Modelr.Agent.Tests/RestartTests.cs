using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using Modelr.Core.Api;
using Modelr.Core.Jobs;

namespace Modelr.Agent.Tests;

public sealed class RestartTests : IDisposable
{
    private readonly string _folder = TestAgent.NewFolder();
    private readonly List<Process> _agents = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>The real program, ended without warning in the middle of a job, as a power cut would.</summary>
    [Fact]
    public async Task AJobCutOffMidwayIsInterruptedNotRerunAndTheQueueCarriesOn()
    {
        int port = FreePort();
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        Process agent = await StartAsync(port, http);
        string cutOff = await QueueAsync(http, "sleep");
        string waiting = await QueueAsync(http, "write");
        await TestAgent.UntilAsync(async () => (await JobAsync(http, cutOff)).Lines.Any(l => l.StartsWith("sleeping", StringComparison.Ordinal)),
            "it is running");
        agent.Kill(entireProcessTree: true);
        await agent.WaitForExitAsync(Token);

        await StartAsync(port, http);
        await TestAgent.UntilAsync(async () => (await JobAsync(http, waiting)).Job.State == JobState.Succeeded, "the next job runs");
        Job job = (await JobAsync(http, cutOff)).Job;
        (job.State, job.Message).Should().Be((JobState.Interrupted, "The agent stopped while this was running."));
    }

    [Fact]
    public async Task StoppingTheAgentInterruptsTheJobAndAPausedQueueStaysPaused()
    {
        string running, waiting;
        await using (TestAgent agent = await TestAgent.StartAsync(_folder))
        {
            running = await agent.QueueFakeAsync("sleep");
            await agent.LineAsync(running, "sleeping");
            waiting = await agent.QueueFakeAsync();
            await agent.PostAsync("/queue/pause");
        }
        await using (TestAgent agent = await TestAgent.StartAsync(_folder))
        {
            (await agent.JobAsync(running)).Job.State.Should().Be(JobState.Interrupted);
            await Task.Delay(300, Token);
            (await agent.JobAsync(waiting)).Job.State.Should().Be(JobState.Queued);
            await agent.PostAsync("/queue/resume");
            (await agent.FinishedAsync(waiting)).Job.State.Should().Be(JobState.Succeeded);
        }
    }

    /// <summary>Also when a test fails, or a real agent would be left running.</summary>
    public void Dispose()
    {
        foreach (Process agent in _agents)
        {
            agent.Kill(entireProcessTree: true);
            agent.WaitForExit();
            agent.Dispose();
        }
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    private async Task<Process> StartAsync(int port, HttpClient http)
    {
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        string program = Path.Combine(AppContext.BaseDirectory, "modelr-agent.dll");
        foreach (string argument in new[] { program, "--data", _folder, "--port", $"{port}" })
            start.ArgumentList.Add(argument);
        Process agent = Process.Start(start)!;
        _agents.Add(agent);
        agent.BeginOutputReadLine();
        await TestAgent.UntilAsync(async () =>
        {
            agent.HasExited.Should().BeFalse("the agent should keep running");
            try
            {
                using HttpResponseMessage answer = await http.GetAsync("/settings", Token);
                return answer.IsSuccessStatusCode;
            }
            catch (HttpRequestException)
            {
                return false; // not listening yet
            }
        }, "the agent answers");
        return agent;
    }

    private static async Task<string> QueueAsync(HttpClient http, string what)
    {
        using HttpResponseMessage response =
            await http.PostAsJsonAsync("/jobs", new NewJob("fake") { Values = TestAgent.Fake(what) }, ApiJson.Options, Token);
        return (await response.Content.ReadFromJsonAsync<List<JobView>>(ApiJson.Options, Token))!.Single().Job.Id;
    }

    private static async Task<JobDetailView> JobAsync(HttpClient http, string id) =>
        (await http.GetFromJsonAsync<JobDetailView>("/jobs/" + id, ApiJson.Options, Token))!;

    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }
}
