// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Xml.Linq;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.Engine.Resources;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests how a computer is kept awake and what starts with it.</summary>
internal sealed class HostTests
{
    /// <summary>The number of locks to try while agents work on Linux.</summary>
    private const int StrongLocks = 3;

    /// <summary>The owner's choice decides, and an idle computer can always be turned off.</summary>
    /// <param name="mode">The owner's choice.</param>
    /// <param name="isBusy">Whether agents work.</param>
    /// <param name="staysAwake">Whether the computer must not sleep.</param>
    /// <param name="staysOn">Whether the computer must not be turned off.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(AwakeMode.Working, false, false, false)]
    [Arguments(AwakeMode.Working, true, true, true)]
    [Arguments(AwakeMode.Always, false, true, false)]
    [Arguments(AwakeMode.Always, true, true, true)]
    [Arguments(AwakeMode.Never, true, false, false)]
    internal async Task OwnerDecidesWhatIsHeld(AwakeMode mode, bool isBusy, bool staysAwake, bool staysOn)
    {
        var needs = HostGuard.Choose(mode, isBusy);
        await Assert.That((needs & HostNeeds.Awake) != 0).IsEqualTo(staysAwake);
        await Assert.That((needs & HostNeeds.Running) != 0).IsEqualTo(staysOn);
    }

    /// <summary>Linux gets the strongest lock first, and a lock never outlives the node.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LocksGetWeakerAndEndWithTheNode()
    {
        var busy = HostGuard.PlanLinux(HostNeeds.Awake | HostNeeds.Running);
        await Assert.That(busy.Length).IsEqualTo(StrongLocks);
        await Assert.That(busy[0]).Contains("--what=sleep:idle:shutdown");
        await Assert.That(busy[0][^1]).Contains($"kill -0 {Environment.ProcessId} ");
        await Assert.That(HostGuard.PlanLinux(HostNeeds.Awake)[0]).Contains("--what=sleep:idle");
        await Assert.That(HostGuard.PlanMac(HostNeeds.Awake)[0]).Contains("caffeinate").And.Contains($"{Environment.ProcessId}");
    }

    /// <summary>A command that is missing or refused is followed by the next one, and nothing runs once the need is over.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NextCommandHoldsTheHost()
    {
        string[] refused = OperatingSystem.IsWindows() ? ["cmd.exe", "/c", "exit 1"] : ["sh", "-c", "exit 1"];
        string[] held = OperatingSystem.IsWindows() ? ["ping.exe", "-n", "60", "127.0.0.1"] : ["sleep", "60"];
        using var guard = new ToolHostGuard(_ => [["agentgrid-tool-that-is-not-installed"], refused, held]);
        guard.Hold(HostNeeds.Awake);
        await Wait.UntilAsync(() => !guard.IsHeld);
        guard.Hold(HostNeeds.Awake);
        await Assert.That(guard.IsHeld).IsTrue();
        guard.Hold(HostNeeds.None);
        await Assert.That(guard.IsHeld).IsFalse();
    }

    /// <summary>Windows accepts the wish and takes it back.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task WindowsStaysAwake()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var guard = new WindowsHostGuard();
        guard.Hold(HostNeeds.Awake);
        await Assert.That(guard.IsHeld).IsTrue();
        guard.Hold(HostNeeds.None);
        await Assert.That(guard.IsHeld).IsFalse();
    }

    /// <summary>The entries that open the application keep strange paths intact.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SignInEntriesAreEscaped()
    {
        await Assert.That(SystemStartup.CreateDesktopEntry("/opt/100% $grid/AgentGrid")).Contains("Exec=\"/opt/100%% \\\\$grid/AgentGrid\" --background\n");
        var list = XDocument.Parse(SystemStartup.CreateAgent("/Apps/A & B/AgentGrid"));
        var values = new List<string>();
        foreach (var element in list.Descendants("string"))
        {
            values.Add(element.Value);
        }

        await Assert.That(values).Contains("/Apps/A & B/AgentGrid");
        await Assert.That(values).Contains("--background");
    }

    /// <summary>The switches show what the operating system says and change it.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SwitchesChangeWhatStarts()
    {
        var startup = new FakeStartup { OpensAtSignIn = true };
        var changes = 0;
        var model = new StartupViewModel(startup, isEmbedded: true, () => changes++);
        await model.LoadAsync();
        await Assert.That(model.IsAppOn).IsTrue();
        await Assert.That(model.IsNodeOn).IsFalse();
        await Assert.That(model.Message).IsEmpty();

        model.IsAppOn = false;
        model.IsNodeOn = true;
        await Wait.UntilAsync(() => model.IsReady && model.Message.StartsWith(FakeStartup.Answer, StringComparison.Ordinal));
        await Assert.That(startup.OpensAtSignIn).IsFalse();
        await Assert.That(await startup.IsNodeOnAsync()).IsTrue();
        await Assert.That(model.Message).Contains("takes over when you quit AgentGrid");
        await Assert.That(changes).IsEqualTo(1);
        await Assert.That((model.HasRights, model.CanChangeRights)).IsEqualTo((false, true));

        model.HasRights = true;
        await Wait.UntilAsync(() => model.IsReady && model.Message == FakeStartup.RightsAnswer);
        await Assert.That(await startup.HasRightsAsync()).IsTrue();
        await Assert.That((model.HasRights, changes)).IsEqualTo((true, 1 + 1));

        model.IsHeadless = true;
        await Wait.UntilAsync(() => model.IsReady && model.IsHeadless);
        await Assert.That(await startup.IsHeadlessAsync()).IsTrue();
        await Assert.That(model.HasRights).IsTrue();
        model.HasRights = false;
        await Wait.UntilAsync(() => model.IsReady && !model.HasRights);
        await Assert.That(model.IsHeadless).IsTrue();

        // Only the service can give these rights.
        model.IsNodeOn = false;
        await Wait.UntilAsync(() => model.IsReady && !model.IsNodeOn);
        await Assert.That(model.IsHeadless).IsFalse();
        await Assert.That((model.HasRights, model.CanChangeRights)).IsEqualTo((false, false));
    }
}
