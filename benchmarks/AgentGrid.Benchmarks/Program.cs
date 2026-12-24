// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Benchmarks;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Toolchains.InProcess.Emit;

// Runs inside this process, so the strict build settings of the repository do not apply to generated projects.
var config = DefaultConfig.Instance.AddJob(Job.Default.WithToolchain(InProcessEmitToolchain.Instance));

_ = BenchmarkSwitcher.FromTypes([typeof(TextBenchmarks), typeof(StatusBenchmarks)]).Run(args.Length > 0 ? args : ["--filter", "*"], config);
