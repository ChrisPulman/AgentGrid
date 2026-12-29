// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Records the expected operating system of a configurable cloud runner.</summary>
internal sealed partial class NodeViewModel
{
    /// <summary>The provider's default environment.</summary>
    private const string DefaultRunner = "Linux (default)";

    /// <summary>Gets the supported Copilot runner choices.</summary>
    public static string[] RunnerChoices { get; } = [DefaultRunner, ExecutionPlatform.Windows, ExecutionPlatform.Unknown];

    /// <summary>Gets whether a hosted agent supports different runner operating systems.</summary>
    public bool CanChooseRunner => Agent.IsHosted && Agent.Kind == AgentKind.Copilot;

    /// <summary>Gets or sets the expected operating system independently of the machine that submits the job.</summary>
    public string RunnerChoice
    {
        get => CloudPlatform.Length == 0 ? DefaultRunner : CloudPlatform;
        set
        {
            if (value is not (DefaultRunner or ExecutionPlatform.Windows or ExecutionPlatform.Unknown))
            {
                return;
            }

            CloudPlatform = value == DefaultRunner ? string.Empty : value;
            Raise(nameof(RunnerChoice));
            RefreshPlatform();
        }
    }

    /// <summary>Gets or sets the saved choice for this installation.</summary>
    private string CloudPlatform
    {
        get;
        set => Change(ref field, value);
    } = string.Empty;
}
