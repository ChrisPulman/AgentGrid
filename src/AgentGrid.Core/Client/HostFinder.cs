// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using System.Security.Authentication;
using AgentGrid.Core.Security;

namespace AgentGrid.Core.Client;

/// <summary>Finds a host by its addresses. The first one that answers with the right certificate is used, because some do not work from here.</summary>
internal static class HostFinder
{
    /// <summary>How long one address may take.</summary>
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(8);

    /// <summary>How long an address may take before the next one is tried as well.</summary>
    private static readonly TimeSpan HeadStart = TimeSpan.FromMilliseconds(250);

    /// <summary>Connects to a host. It learns nothing about the caller yet.</summary>
    /// <param name="endpoint">The host.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>The connection.</returns>
    /// <exception cref="IOException">The host cannot be reached.</exception>
    internal static async Task<SecureChannel> FindAsync(NodeEndpoint endpoint, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(endpoint.RelayPort);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(endpoint.RelayPort, IPEndPoint.MaxPort);
        try
        {
            return await DirectAsync(endpoint, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException) when (endpoint.RelayPort != 0 && !endpoint.Forwarded && !cancellationToken.IsCancellationRequested)
        {
            var fallback = endpoint with { Port = endpoint.RelayPort };
            var channel = await OpenAsync(TimeSpan.Zero, endpoint.Hosts[0], IPAddress.Loopback, fallback, cancellationToken).ConfigureAwait(false);
            channel.Relayed = true;
            return channel;
        }
    }

    /// <summary>Tries known addresses before connecting through a relay.</summary>
    /// <param name="endpoint">Paired node.</param>
    /// <param name="cancellationToken">Stops discovery.</param>
    /// <returns>Certificate-verified connection.</returns>
    private static async Task<SecureChannel> DirectAsync(NodeEndpoint endpoint, CancellationToken cancellationToken)
    {
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        List<Task<SecureChannel>> attempts = [];
        foreach (var host in endpoint.KeepOrder ? endpoint.Hosts : DeviceRoutes.Order(endpoint.Hosts))
        {
            var delay = HeadStart * attempts.Count;
            if (IPAddress.TryParse(host, out var address))
            {
                attempts.Add(OpenAsync(delay, host, address, endpoint, ending.Token));
                continue;
            }

            // Asked for all addresses of a name, a system sometimes returns only the IPv6 one, where the host does not listen.
            attempts.Add(ResolveAsync(delay, host, AddressFamily.InterNetwork, endpoint, ending.Token));
            attempts.Add(ResolveAsync(delay, host, AddressFamily.InterNetworkV6, endpoint, ending.Token));
        }

        return await ChooseAsync(attempts, ending, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Waits for the first attempt that works and ends the others.</summary>
    /// <param name="attempts">The attempts.</param>
    /// <param name="ending">Ends the attempts.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>The connection.</returns>
    /// <exception cref="IOException">None of them works.</exception>
    private static async Task<SecureChannel> ChooseAsync(List<Task<SecureChannel>> attempts, CancellationTokenSource ending, CancellationToken cancellationToken)
    {
        List<Task<SecureChannel>> open = [.. attempts];
        while (open.Count > 0)
        {
            var attempt = await Task.WhenAny(open).ConfigureAwait(false);
            _ = open.Remove(attempt);
            if (!attempt.IsCompletedSuccessfully)
            {
                // Reading the problem tells the runtime that nobody has overlooked it.
                _ = attempt.Exception;
                continue;
            }

            await ending.CancelAsync().ConfigureAwait(false);
            await CloseAsync(open).ConfigureAwait(false);
            return await attempt.ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var problem = FindProblem(attempts);
        ExceptionDispatchInfo.Throw(problem);
        throw problem;
    }

    /// <summary>Tries every address of a name that is not tried already.</summary>
    /// <param name="delay">The head start of the addresses before it.</param>
    /// <param name="name">The name.</param>
    /// <param name="family">The kind of address to use.</param>
    /// <param name="endpoint">The host's other addresses, port and certificate.</param>
    /// <param name="cancellationToken">Stops the attempts.</param>
    /// <returns>The connection.</returns>
    /// <exception cref="IOException">The name does not help.</exception>
    private static async Task<SecureChannel> ResolveAsync(TimeSpan delay, string name, AddressFamily family, NodeEndpoint endpoint, CancellationToken cancellationToken)
    {
        await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        List<Task<SecureChannel>> attempts = [];
        try
        {
            foreach (var address in await Dns.GetHostAddressesAsync(name, family, cancellationToken).WaitAsync(Timeout, cancellationToken).ConfigureAwait(false))
            {
                if (!endpoint.Hosts.Contains(address.ToString()))
                {
                    attempts.Add(OpenAsync(HeadStart * attempts.Count, name, address, endpoint, ending.Token));
                }
            }
        }
        catch (Exception exception) when (exception is SocketException or TimeoutException)
        {
            throw new IOException($"No computer with the name {name} was found.", new SocketException((int)SocketError.HostNotFound));
        }

        return attempts.Count > 0
            ? await ChooseAsync(attempts, ending, cancellationToken).ConfigureAwait(false)
            : throw new IOException($"The name {name} leads to an address that is known already.", new SocketException((int)SocketError.NoData));
    }

    /// <summary>Closes the connections that were opened a moment too late.</summary>
    /// <param name="attempts">The other attempts.</param>
    /// <returns>A task that completes when all attempts are over.</returns>
    private static async Task CloseAsync(List<Task<SecureChannel>> attempts)
    {
        foreach (var attempt in attempts)
        {
            await ((Task)attempt).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (attempt.IsCompletedSuccessfully)
            {
                await (await attempt.ConfigureAwait(false)).DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>Chooses what to tell the user. The addresses that are most likely to work come first.</summary>
    /// <param name="attempts">The attempts, which have all failed.</param>
    /// <returns>The problem.</returns>
    private static Exception FindProblem(List<Task<SecureChannel>> attempts)
    {
        var failed = attempts.Find(static attempt => !IsUnknown(attempt.Exception?.InnerException?.InnerException)) ?? attempts.Find(static attempt => attempt.IsFaulted);
        return failed?.Exception?.InnerException ?? new IOException("This host only accepts connections from its own machine.");
    }

    /// <summary>Checks whether a name has no address of the wanted kind.</summary>
    /// <param name="exception">What the system said.</param>
    /// <returns>Whether that is the reason.</returns>
    private static bool IsUnknown(Exception? exception) =>
        exception is SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.NoData or SocketError.NoRecovery or SocketError.TryAgain };

    /// <summary>Tries one address after the ones before it had a head start.</summary>
    /// <param name="delay">The head start.</param>
    /// <param name="host">The name or number, as the user knows it.</param>
    /// <param name="address">The address.</param>
    /// <param name="endpoint">The host's port and certificate.</param>
    /// <param name="cancellationToken">Stops the attempt.</param>
    /// <returns>The connection.</returns>
    /// <exception cref="IOException">The address does not work, or another computer has answered.</exception>
    private static async Task<SecureChannel> OpenAsync(TimeSpan delay, string host, IPAddress address, NodeEndpoint endpoint, CancellationToken cancellationToken)
    {
        await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(Timeout);
        var client = new TcpClient(address.AddressFamily) { NoDelay = true };
        SslStream? stream = null;
        try
        {
            await client.ConnectAsync(address, endpoint.Port, deadline.Token).ConfigureAwait(false);
            stream = new(client.GetStream());
            await stream.AuthenticateAsClientAsync(CreateOptions(endpoint.Fingerprint), deadline.Token).ConfigureAwait(false);
            return new(client, stream, host);
        }
        catch (Exception exception)
        {
            var isConnected = stream is not null;
            if (stream is not null)
            {
                await stream.DisposeAsync().ConfigureAwait(false);
            }

            client.Dispose();
            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            throw new IOException(Explain(exception, isConnected, host, endpoint), exception);
        }
    }

    /// <summary>Creates TLS settings that trust only the pinned certificate.</summary>
    /// <param name="fingerprint">The certificate to expect.</param>
    /// <returns>The settings.</returns>
    private static SslClientAuthenticationOptions CreateOptions(string fingerprint) => new()
    {
        TargetHost = "agentgrid",
        EnabledSslProtocols = SslProtocols.None,
        RemoteCertificateValidationCallback = (_, certificate, _, _) => CertificatePin.Matches(certificate, fingerprint),
    };

    /// <summary>Says in plain words why an address does not work.</summary>
    /// <param name="exception">The cause.</param>
    /// <param name="isConnected">Whether something has answered there.</param>
    /// <param name="host">The name or number.</param>
    /// <param name="endpoint">The host. Without a secret it is being paired.</param>
    /// <returns>The words.</returns>
    private static string Explain(Exception exception, bool isConnected, string host, NodeEndpoint endpoint) => exception switch
    {
        AuthenticationException when endpoint.Token.Length == 0 => $"{host} is not the computer that created the pairing code. Create a new code there.",
        AuthenticationException => $"Another computer answers at {host}. If AgentGrid was set up again there, pair it with a new code.",
        SocketException { SocketErrorCode: SocketError.ConnectionRefused } =>
            $"{host} is there, but no AgentGrid node accepts connections on port {endpoint.Port}. Start AgentGrid on it and turn on Other computers may connect.",
        OperationCanceledException when isConnected => $"{host} accepted the connection on port {endpoint.Port}, but did not answer.",
        SocketException or OperationCanceledException when !isConnected =>
            $"{host} does not answer on port {endpoint.Port}. It is off or in another network, AgentGrid does not run there, or its firewall blocks AgentGrid.",
        _ => $"{host} closed the connection. It may only accept computers over Tailscale.",
    };
}
