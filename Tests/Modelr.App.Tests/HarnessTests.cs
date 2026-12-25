using Modelr.App.Services;

namespace Modelr.App.Tests;

public sealed class HarnessTests
{
    /// <summary>
    /// Something left over from one test, such as Windows saying its folder was deleted, must not take the window thread that
    /// the next test is about to set up (seen on 2026-12-24: "a different thread owns it", in whichever test came next).
    /// </summary>
    [Fact]
    public async Task WhatIsLeftOfOneTestDoesntStopTheNext()
    {
        AppHost? left = null;
        await TestApp.Run(async () =>
        {
            await using UiHarness ui = UiHarness.Start();
            left = ui.Host;
        });
        // All through the next few tests being set up, as only one moment of it is open to this.
        using var stop = new CancellationTokenSource();
        var late = new Thread(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                left!.Post(() => { });
                Thread.SpinWait(200);
            }
        });
        late.Start();
        try
        {
            for (int i = 0; i < 5; i++)
                await TestApp.Run(() => Task.CompletedTask);
        }
        finally
        {
            await stop.CancelAsync();
            late.Join();
        }
    }
}
