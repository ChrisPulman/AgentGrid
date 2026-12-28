// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Runtime.InteropServices;
using AgentGrid.App.Services.Diagnostics;

namespace AgentGrid.App.ViewModels;

/// <summary>Stages one review at a time and never publishes evidence automatically.</summary>
internal sealed class DiagnosticsViewModel : ViewModel
{
    /// <summary>Connected and remembered machines.</summary>
    private readonly Func<HostViewModel[]> _hosts;

    /// <summary>Bounded in-process observations.</summary>
    private readonly TimingTrace _trace;

    /// <summary>Stages an unsent task.</summary>
    private readonly Func<string, bool> _investigate;

    /// <summary>Copies a local draft and opens a blank issue form.</summary>
    private readonly Func<string, Task<bool>> _issue;

    /// <summary>Machines bound to this health snapshot.</summary>
    private HostViewModel[] _snapshot = [];

    /// <summary>Reviewed findings.</summary>
    private HostFinding[] _findings = [];

    /// <summary>Single-use operation bound to the displayed preview.</summary>
    private Func<Task<string>>? _action;

    /// <summary>Initializes a new instance of the <see cref="DiagnosticsViewModel"/> class.</summary>
    /// <param name="hosts">Current host snapshot.</param>
    /// <param name="trace">Local timing history.</param>
    /// <param name="investigate">Unsent investigation callback.</param>
    /// <param name="issue">Issue draft callback.</param>
    internal DiagnosticsViewModel(Func<HostViewModel[]> hosts, TimingTrace trace, Func<string, bool> investigate, Func<string, Task<bool>> issue)
    {
        _hosts = hosts;
        _trace = trace;
        _investigate = investigate;
        _issue = issue;
        Refresh();
    }

    /// <summary>Gets the running build and architecture.</summary>
    public string Version { get; } = $"{SettingsViewModel.Version} · {RuntimeInformation.RuntimeIdentifier}";

    /// <summary>Gets the redacted fleet summary.</summary>
    public string Summary { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the local selector labels, excluded from exported evidence.</summary>
    public string[] Hosts { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets or sets the selected repair target.</summary>
    public int SelectedIndex
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Cancel();
            NotifyPlan();
        }
    } = -1;

    /// <summary>Gets the proposed action without executing it.</summary>
    public string Plan => Current?.Plan ?? "No paired hosts are available.";

    /// <summary>Gets a value indicating whether the selected remedy is available.</summary>
    public bool CanRepair => !Busy && !Pending && Current?.CanApply == true;

    /// <summary>Gets a value indicating whether a confirmed operation is running.</summary>
    public bool Busy { get; private set => Set(ref field, value); }

    /// <summary>Gets the timing statistics.</summary>
    public string Timings { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the complete evidence preview, independent of local labels.</summary>
    public string Evidence { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the result of the last action.</summary>
    public string Status { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the specific operation awaiting confirmation.</summary>
    public string Approval { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets a value indicating whether one approval is pending.</summary>
    public bool Pending => _action is not null;

    /// <summary>Gets a value indicating whether the user can now review an unsent task.</summary>
    internal bool InvestigationReady { get; private set; }

    /// <summary>Gets the selected finding safely during a list update.</summary>
    private HostFinding? Current => SelectedIndex >= 0 && SelectedIndex < _findings.Length ? _findings[SelectedIndex] : null;

    /// <summary>Rechecks health without reconnecting or probing any machine.</summary>
    internal void Refresh()
    {
        if (Busy)
        {
            return;
        }

        Cancel();
        var previous = Current is null ? null : _snapshot[SelectedIndex];
        _snapshot = _hosts();
        _findings = new HostFinding[_snapshot.Length];
        var labels = new string[_snapshot.Length];
        for (var i = 0; i < _snapshot.Length; i++)
        {
            var host = _snapshot[i];
            labels[i] = $"Host {i + 1} · {host.Name}";
            _findings[i] = HostHealth.Check(host, i + 1);
        }

        Hosts = labels;
        var index = Array.IndexOf(_snapshot, previous);
        SelectedIndex = index >= 0 || _snapshot.Length == 0 ? index : 0;
        Summary = _snapshot.Length == 0 ? "No paired hosts." : string.Join(Environment.NewLine, Array.ConvertAll(_findings, static finding => finding.Summary));
        Timings = _trace.Describe();
        Evidence = $"{Version}\n\nHost health\n{Summary}\n\nObserved timings\n{Timings}";
        NotifyPlan();
    }

    /// <summary>Forgets timing samples and revokes any review.</summary>
    internal void ClearTimings()
    {
        if (Busy)
        {
            return;
        }

        _trace.Clear();
        Refresh();
        Status = "Local timing history cleared.";
    }

    /// <summary>Stages one host-specific repair with a second eligibility check.</summary>
    internal void ReviewRepair()
    {
        if (!CanRepair || Current is not { } finding)
        {
            return;
        }

        var index = SelectedIndex;
        var host = _snapshot[index];
        var endpoint = host.Saved;
        Stage($"Apply to {Hosts[index]}?\n{finding.Plan}", () =>
            Array.IndexOf(_hosts(), host) == index && host.Saved == endpoint
                ? HostHealth.ApplyAsync(host, index + 1, finding.ActionKey)
                : Task.FromResult("Host changed. Refresh and review a new plan."));
    }

    /// <summary>Stages a local-only export of the reviewed snapshot.</summary>
    /// <param name="path">Selected ZIP path.</param>
    internal void ReviewExport(string path)
    {
        var text = Evidence;
        Stage($"Create a local ZIP with the displayed evidence?\n{path}\nNothing will be uploaded.\n\n{text}", () =>
        {
            DiagnosticBundle.Write(path, text);
            return Task.FromResult("Local ZIP created. Review its contents before sharing.");
        });
    }

    /// <summary>Prepares the exact version-pinned investigation request.</summary>
    internal void ReviewInvestigation()
    {
        var prompt = $"""
            Investigate the installed {Version} using the diagnostic evidence below. Check that any source or release notes match this build.
            Explain likely causes, uncertainty, safe verification steps and a proposed repair. Do not modify files, run repairs, upload data or post issues.

            {Evidence}
            """;
        Stage($"Create an unsent task? Review the provider and press Send separately.\n\n{prompt}", () => StageTaskAsync(prompt));
    }

    /// <summary>Reviews issue preparation separately from an export or provider request.</summary>
    internal void ReviewIssue()
    {
        var text = $"### Installed version and diagnostics\n\n```text\n{Evidence}\n```\n\n### Steps to reproduce\n\n### Expected behavior\n\n### Actual behavior";
        Stage($"Replace the clipboard and open a blank GitHub form? Paste and submit separately.\n\n{text}", async () =>
            await _issue(text) ? "Draft copied. Review it before pasting into GitHub." : "Could not open the issue form. Check clipboard and browser access.");
    }

    /// <summary>Revokes the current approval.</summary>
    internal void Cancel()
    {
        _action = null;
        Approval = string.Empty;
        Raise(nameof(Pending));
        Raise(nameof(CanRepair));
    }

    /// <summary>Consumes one approval before starting the selected operation.</summary>
    /// <returns>Completion of the reviewed action.</returns>
    internal async Task ConfirmAsync()
    {
        if (Busy || _action is not { } execute)
        {
            return;
        }

        Busy = true;
        Cancel();
        try
        {
            Status = await execute();
        }
        catch (Exception error) when (CanReport(error))
        {
            Status = "Action failed. Check the destination, permissions and availability, then review again. Existing archives are never replaced.";
        }
        finally
        {
            Busy = false;
            Refresh();
        }
    }

    /// <summary>Identifies recoverable desktop and file errors without echoing sensitive messages.</summary>
    /// <param name="error">The operation failure.</param>
    /// <returns>Whether to report a safe retry message.</returns>
    private static bool CanReport(Exception error) => error is IOException or UnauthorizedAccessException or InvalidOperationException
        or InvalidDataException or ArgumentException or Win32Exception or NotSupportedException or System.Runtime.InteropServices.COMException;

    /// <summary>Stages an approved prompt without dispatching it.</summary>
    /// <param name="prompt">Version-specific investigation.</param>
    /// <returns>Local feedback.</returns>
    private Task<string> StageTaskAsync(string prompt)
    {
        if (!_investigate(prompt))
        {
            return Task.FromResult("Finish your existing draft, goal or account selection first. No changes were made.");
        }

        InvestigationReady = true;
        return Task.FromResult("Review the investigation before sending.");
    }

    /// <summary>Holds one action for a separate confirmation.</summary>
    /// <param name="description">Destination and scope.</param>
    /// <param name="action">The single approved operation.</param>
    private void Stage(string description, Func<Task<string>> action)
    {
        if (Pending || Busy)
        {
            return;
        }

        Status = string.Empty;
        Approval = description;
        _action = action;
        Raise(nameof(Pending));
        Raise(nameof(CanRepair));
    }

    /// <summary>Updates the dry run after a selection or snapshot change.</summary>
    private void NotifyPlan()
    {
        Raise(nameof(Plan));
        Raise(nameof(CanRepair));
    }
}
