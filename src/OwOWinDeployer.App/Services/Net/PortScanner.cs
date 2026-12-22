using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace OwOWinDeployer.App.Services.Net;

/// <summary><c>Closed</c>: the host answered and refused. <c>NoReply</c>: nothing came back, usually a firewall.</summary>
public enum PortState { Open, Closed, NoReply }

public readonly record struct PortResult(int Port, PortState State, int Milliseconds);

/// <summary>TCP connect scan with a bounded number of attempts in flight.</summary>
public static class PortScanner
{
    public const int MaxParallel = 100;

    public static async Task<IPAddress> ResolveAsync(string host, CancellationToken ct)
    {
        if (IPAddress.TryParse(host, out var literal)) return literal;
        var all = await Dns.GetHostAddressesAsync(host, ct);
        return Array.Find(all, a => a.AddressFamily == AddressFamily.InterNetwork) ?? all.FirstOrDefault()
            ?? throw new SocketException((int)SocketError.HostNotFound);
    }

    /// <summary>Reports each port as it completes, from worker threads and in no particular order.</summary>
    public static Task ScanAsync(IPAddress address, IReadOnlyList<int> ports, TimeSpan timeout, Action<PortResult> onResult, CancellationToken ct)
        => Parallel.ForEachAsync(ports, new ParallelOptions { MaxDegreeOfParallelism = MaxParallel, CancellationToken = ct }, async (port, token) =>
        {
            var result = await ProbeAsync(address, port, timeout, token);
            // One lost packet must not hide an open port.
            if (result.State == PortState.NoReply) result = await ProbeAsync(address, port, timeout, token);
            onResult(result);
        });

    private static async Task<PortResult> ProbeAsync(IPAddress address, int port, TimeSpan timeout, CancellationToken ct)
    {
        using var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        DisableConnectRetries(socket, timeout);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        var clock = Stopwatch.StartNew();
        try
        {
            await socket.ConnectAsync(new IPEndPoint(address, port), limit.Token);
            return new(port, PortState.Open, (int)clock.ElapsedMilliseconds);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return new(port, PortState.NoReply, (int)clock.ElapsedMilliseconds); }
        catch (SocketException e) when (e.SocketErrorCode == SocketError.ConnectionRefused) { return new(port, PortState.Closed, (int)clock.ElapsedMilliseconds); }
        catch (SocketException) { return new(port, PortState.NoReply, (int)clock.ElapsedMilliseconds); }
    }

    /// <summary>Windows repeats a refused connection for about two seconds before reporting it, which would make
    /// every closed port look like one that never answered.</summary>
    private static void DisableConnectRetries(Socket socket, TimeSpan timeout)
    {
        const int sioTcpInitialRto = unchecked((int)0x98000011);
        const byte noRetransmissions = 0xFE;
        var rtt = BitConverter.GetBytes((ushort)Math.Clamp(timeout.TotalMilliseconds, 300, 60000));
        try { socket.IOControl(sioTcpInitialRto, new byte[] { rtt[0], rtt[1], noRetransmissions, 0 }, null); }
        catch (SocketException) { /* not supported here: closed ports are then reported as unanswered */ }
    }

    private static readonly Dictionary<int, string> Services = new()
    {
        [20] = "FTP data", [21] = "FTP", [22] = "SSH", [23] = "Telnet", [25] = "SMTP", [53] = "DNS", [80] = "HTTP", [110] = "POP3",
        [111] = "RPC", [123] = "NTP", [135] = "MS RPC", [139] = "NetBIOS", [143] = "IMAP", [389] = "LDAP", [443] = "HTTPS", [445] = "SMB",
        [465] = "SMTPS", [587] = "SMTP", [631] = "IPP", [636] = "LDAPS", [873] = "rsync", [990] = "FTPS", [993] = "IMAPS", [995] = "POP3S",
        [1080] = "SOCKS", [1433] = "SQL Server", [1521] = "Oracle", [1883] = "MQTT", [2049] = "NFS", [2375] = "Docker", [3000] = "Dev server",
        [3240] = "USB/IP", [3306] = "MySQL", [3389] = "RDP", [5173] = "Vite", [5432] = "PostgreSQL", [5672] = "AMQP", [5900] = "VNC", [5985] = "WinRM",
        [6379] = "Redis", [7890] = "Proxy", [8000] = "HTTP", [8080] = "HTTP", [8443] = "HTTPS", [9000] = "HTTP", [9090] = "HTTP", [9200] = "Elasticsearch",
        [11434] = "Ollama", [27017] = "MongoDB",
    };

    /// <summary>What usually listens on the port. It is a convention, not a detection.</summary>
    public static string UsualService(int port) => Services.GetValueOrDefault(port, "");
}
