// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace AgentGrid.App.Desktop;

/// <summary>Runs Windows accessibility and capture in a disposable Windows PowerShell process.</summary>
internal sealed class WindowsDesktopService : IDesktopService
{
    /// <inheritdoc/>
    public async Task<DesktopTarget[]> ListAsync(CancellationToken token)
    {
        using var response = await RunAsync("list", null, null, token).ConfigureAwait(false);
        var targets = new List<DesktopTarget>();
        foreach (var item in response.RootElement.GetProperty("Targets").EnumerateArray())
        {
            targets.Add(ReadTarget(item));
        }

        return [.. targets];
    }

    /// <inheritdoc/>
    public async Task<DesktopCapture> CaptureAsync(DesktopTarget target, CancellationToken token)
    {
        using var response = await RunAsync("capture", target, null, token).ConfigureAwait(false);
        var root = response.RootElement;
        var buttons = new List<DesktopButton>();
        foreach (var item in root.GetProperty("Buttons").EnumerateArray())
        {
            buttons.Add(new(item.GetProperty("Id").GetInt32(), item.GetProperty("Name").GetString()!, item.GetProperty("Identity").GetString()!));
        }

        return new(target, Convert.FromBase64String(root.GetProperty("Png").GetString()!), root.GetProperty("Context").GetString()!, [.. buttons]);
    }

    /// <inheritdoc/>
    public async Task InvokeAsync(DesktopCapture capture, int id, CancellationToken token)
    {
        foreach (var button in capture.Buttons)
        {
            if (button.Id != id)
            {
                continue;
            }

            using var response = await RunAsync("invoke", capture.Target, button, token).ConfigureAwait(false);
            return;
        }

        throw new InvalidOperationException("That button is not part of the reviewed capture. Capture the window again.");
    }

    /// <summary>Reads one exact process and window identity.</summary>
    /// <param name="item">Window descriptor.</param>
    /// <returns>Window identity.</returns>
    private static DesktopTarget ReadTarget(JsonElement item) => new(
        item.GetProperty("Handle").GetInt64(),
        item.GetProperty("ProcessId").GetInt32(),
        item.GetProperty("Started").GetInt64(),
        item.GetProperty("Name").GetString()!,
        item.GetProperty("Title").GetString()!);

    /// <summary>Prepares a local helper without embedding untrusted data in the command.</summary>
    /// <param name="operation">Fixed operation.</param>
    /// <param name="target">Reviewed window.</param>
    /// <param name="button">Approved action.</param>
    /// <returns>Isolated process configuration.</returns>
    private static ProcessStartInfo Prepare(string operation, DesktopTarget? target, DesktopButton? button)
    {
        var request = new System.Buffers.ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(request))
        {
            writer.WriteStartObject();
            writer.WriteString("Operation", operation);
            if (target is not null)
            {
                writer.WriteNumber("Handle", target.Handle);
                writer.WriteNumber("ProcessId", target.ProcessId);

                // JSON numbers in Windows PowerShell otherwise lose precision for ticks.
                writer.WriteString("Started", target.Started.ToString(CultureInfo.InvariantCulture));
                writer.WriteString("Name", target.Name);
                writer.WriteString("Title", target.Title);
            }

            if (button is not null)
            {
                writer.WriteString("Identity", button.Identity);
                writer.WriteString("ButtonName", button.Name);
            }

            writer.WriteEndObject();
        }

        var start = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        const string script = "& ([scriptblock]::Create([Console]::In.ReadToEnd()))";
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-Sta", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(script)) })
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment["AGENTGRID_DESKTOP_REQUEST"] = Encoding.UTF8.GetString(request.WrittenSpan);
        return start;
    }

    /// <summary>Runs one bounded inspection or action.</summary>
    /// <param name="operation">Fixed operation.</param>
    /// <param name="target">Reviewed window.</param>
    /// <param name="button">Approved action.</param>
    /// <param name="token">Owner lifetime.</param>
    /// <returns>Helper result.</returns>
    /// <exception cref="InvalidOperationException">The window cannot be inspected safely.</exception>
    private static async Task<JsonDocument> RunAsync(string operation, DesktopTarget? target, DesktopButton? button, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new InvalidOperationException("Desktop capture is available on Windows only.");
        }

        const int timeoutSeconds = 20;
        const int maximumLength = 24_000_000;
        var start = Prepare(operation, target, button);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        using var process = new Process { StartInfo = start };
        try
        {
            token.ThrowIfCancellationRequested();
            _ = process.Start();
            await using var registration = timeout.Token.UnsafeRegister(
                static state =>
                {
                    try
                    {
                        ((Process)state!).Kill(entireProcessTree: true);
                    }
                    catch (InvalidOperationException)
                    {
                        // The helper already exited.
                    }
                },
                process);
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var errors = process.StandardError.ReadToEndAsync(timeout.Token);
            await using var resource = typeof(WindowsDesktopService).Assembly.GetManifestResourceStream("AgentGrid.Desktop.WindowsDesktopHelper.ps1")
                ?? throw new InvalidOperationException("The Windows desktop helper is unavailable.");
            using var reader = new StreamReader(resource);
            await process.StandardInput.WriteAsync(await reader.ReadToEndAsync(timeout.Token).ConfigureAwait(false)).ConfigureAwait(false);
            process.StandardInput.Close();
            var status = await process.WaitForExitStatusAsync(timeout.Token).ConfigureAwait(false);
            var json = await output.ConfigureAwait(false);
            _ = await errors.ConfigureAwait(false);
            if (status.ExitCode != 0 || json.Length > maximumLength)
            {
                throw new InvalidOperationException("Windows could not safely inspect this window. Close sensitive fields and capture it again.");
            }

            return JsonDocument.Parse(json);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new InvalidOperationException("The Windows desktop helper timed out. No further desktop action was requested.");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new InvalidOperationException("The Windows desktop helper could not start.");
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("Windows returned an incomplete desktop inspection. Capture the window again.");
        }
    }
}
