using Modelr.Core.Api;
using Modelr.Core.Connection;

namespace Modelr.Client.Tests;

/// <summary>Following jobs to their end without a window, beside another program that saves results too.</summary>
public sealed class FollowingTests : IAsyncLifetime
{
    private readonly string _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Modelr.Tests", Guid.NewGuid().ToString("N"))).FullName;

    private LocalAgent _agent = null!;
    private Workplace _place = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _agent = await LocalAgent.StartAsync();
        _place = new Workplace(new AppPaths(_folder), "test");
    }

    public async ValueTask DisposeAsync()
    {
        _place.Dispose();
        await _agent.DisposeAsync();
        await TestFolder.DeleteAsync(_folder);
    }

    [Fact]
    public async Task ALostConnectionIsOpenedAgainAndTheResultStillSaved()
    {
        string target = Directory.CreateDirectory(Path.Combine(_folder, "out")).FullName;
        int opened = 0;
        var details = new ConnectionSettings { Address = "mac.test", User = "someone", Alias = "mac", SshProgram = @"C:\ssh.exe", SshConfig = @"C:\config" };
        using AgentConnection connection = await AgentConnection.OpenAsync(details, (_, _) => { opened++; return new DirectTunnel(_agent.Port); }, _ => { }, Token);
        ModuleView fake = (await connection.Client.ModulesAsync(Token)).Single(m => m.Id == "fake");
        await connection.Client.PauseAsync(true, Token);
        MakeOutcome made = await _place.Making.MakeAsync(connection.Client, new MakeRequest(fake.Description!)
        {
            Values = new Dictionary<string, string> { ["prompt"] = "a fox" }, HowMany = "1", SaveTo = target,
        }, _ => { }, Token);
        made.IsProblem.Should().BeFalse(made.Message);

        List<string> said = [];
        var lost = new TaskCompletionSource();
        var held = new TaskCompletionSource();
        Task<bool> following = new JobFollower(connection, _place.Keeper, _ => { }, line =>
        {
            said.Add(line.Name);
            if (line.Name == "Held")
                held.TrySetResult();
            if (line.Name == "Waiting")
                lost.TrySetResult();
        }).RunAsync([.. made.Queued.Select(j => j.Job.Id)], Token);
        await held.Task.WaitAsync(TimeSpan.FromSeconds(20), Token);
        await _agent.StopAsync();
        await lost.Task.WaitAsync(TimeSpan.FromSeconds(20), Token);
        await _agent.StartAgainAsync();
        using (AgentClient other = _agent.Client())
            await other.PauseAsync(false, Token);

        (await following.WaitAsync(TimeSpan.FromSeconds(60), Token)).Should().BeTrue(string.Join(", ", said));
        said.Should().EndWith("Saved");
        opened.Should().BeGreaterThan(1);
        Directory.GetFiles(target).Should().ContainSingle();
    }

    /// <summary>
    /// The app and a command, both open: a quick job can be done, and seen by the app, before the command has recorded which
    /// folder it goes to. The app has to wait for that, or it saves it in the wrong one.
    /// </summary>
    [Fact]
    public async Task AResultIsNotSavedWhileAnotherProgramIsStillSayingWhereItGoes()
    {
        string usual = Directory.CreateDirectory(Path.Combine(_folder, "usual")).FullName, chosen = Directory.CreateDirectory(Path.Combine(_folder, "chosen")).FullName;
        _place.Preferences.Change(s => s with { ResultsFolder = usual });
        using AgentClient client = _agent.Client();
        var command = new ResultFiles(new AppPaths(_folder).Results);
        JobView job;
        Task<SavedHere> app;
        using (await command.QueuingAsync(Token))
        {
            job = (await client.QueueAsync(new NewJob("fake") { Values = new Dictionary<string, string> { ["prompt"] = "a fox", ["name"] = "fox" } }, Token)).Queued[0];
            FileView? file;
            while ((file = (await client.FilesAsync(Token)).FirstOrDefault(f => f.JobId == job.Job.Id)) is null)
                await Task.Delay(20, Token);
            app = _place.Keeper.SaveAsync(client, file, Token);
            await Task.WhenAny(app, Task.Delay(500, Token));
            command.SendTo(chosen, [job.Job.Id]);
        }
        (await app).Path.Should().StartWith(chosen);
        Directory.GetFiles(usual).Should().BeEmpty();
    }
}
