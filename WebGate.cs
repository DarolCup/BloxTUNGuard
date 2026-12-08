using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal sealed class WebGate : IDisposable {
    internal static readonly string[] Domains = {
        "roblox.com", "roblox.net", "roblox.org", "roblox.cn", "roblox.co", "rbxcdn.com",
        "rbxcdn.net", "rbxcdn-cn.com", "rblx.co", "rbx.gg", "robloxlabs.com",
        "robloxdev.com", "robloxapi.com", "robux.com"
    };

    private readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
    private readonly object sync = new object();
    private readonly HashSet<TcpClient> sessions = new HashSet<TcpClient>();
    private readonly SemaphoreSlim capacity = new SemaphoreSlim(96);
    private readonly string probeHeader = "X-RbxGuard-Probe: " + Guid.NewGuid().ToString("N");
    internal event Action Blocked;
    private int tunnel;
    private bool disposed;

    internal WebGate() {
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        ProxyUrl = "http://127.0.0.1:" + port + "/rbxguard-" + Guid.NewGuid().ToString("N") + ".pac";
        ProxyPort = port;
        Task.Run((Func<Task>)Accept);
    }

    internal string ProxyUrl { get; private set; }
    internal int ProxyPort { get; private set; }
    internal int TunnelIndex { get { lock (sync) { return tunnel; } } }

    internal static bool Matches(string host) {
        host = host.TrimEnd('.');
        return Domains.Any(domain => host.Equals(domain, StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase));
    }

    internal void SetTunnel(int index) {
        lock (sync) {
            if (tunnel == index) return;
            tunnel = index;
            foreach (TcpClient client in sessions) client.Close();
        }
    }

    private async Task Accept() {
        while (true) {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync().ConfigureAwait(false); }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { return; }
            if (!capacity.Wait(0)) { client.Close(); continue; }
            Handle(client);
        }
    }

    private async void Handle(TcpClient client) {
        try {
            using (client)
            using (var handshake = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
            using (handshake.Token.Register(client.Close)) {
                NetworkStream stream = client.GetStream();
                byte[] header = await ReadHeader(stream).ConfigureAwait(false);
                if (header == null) return;
                string[] lines = Encoding.GetEncoding(28591).GetString(header).Split(new[] { "\r\n" }, StringSplitOptions.None);
                string[] request = lines[0].Split(' ');
                if (request.Length != 3) return;
                if (request[0] == "GET" && request[1] == new Uri(ProxyUrl).AbsolutePath) {
                    await Reply(stream, "200 OK", "application/x-ns-proxy-autoconfig", PacScript()).ConfigureAwait(false);
                    return;
                }

                bool connect = request[0] == "CONNECT";
                Uri target;
                if (!Uri.TryCreate(connect ? "https://" + request[1] : request[1], UriKind.Absolute, out target) ||
                    (!connect && target.Scheme != "http") || target.UserInfo.Length != 0 ||
                    !Matches(target.IdnHost) || (connect && target.Port != 443) ||
                    (!connect && target.Port != 80)) {
                    await Reply(stream, "403 Forbidden", "text/plain", "BloxTUNGuard").ConfigureAwait(false);
                    return;
                }

                int index;
                lock (sync) {
                    if (disposed) return;
                    index = tunnel;
                    if (index != 0) sessions.Add(client);
                }
                if (index == 0) {
                    var blocked = Blocked;
                    if (blocked != null && !lines.Contains(probeHeader, StringComparer.OrdinalIgnoreCase)) blocked();
                    await Reply(stream, "403 Forbidden", "text/plain; charset=utf-8", "BloxTUNGuard: включите VPN в режиме TUN.").ConfigureAwait(false);
                    return;
                }

                using (TcpClient remote = await Connect(target.IdnHost.TrimEnd('.'), target.Port, index, handshake.Token).ConfigureAwait(false)) {
                    if (remote == null) {
                        await Reply(stream, "502 Bad Gateway", "text/plain", "BloxTUNGuard: TUN route unavailable.").ConfigureAwait(false);
                        return;
                    }
                    lock (sync) { if (disposed || tunnel != index) return; }
                    handshake.CancelAfter(Timeout.Infinite);
                    NetworkStream upstream = remote.GetStream();
                    if (connect) {
                        byte[] accepted = Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection Established\r\n\r\n");
                        await stream.WriteAsync(accepted, 0, accepted.Length).ConfigureAwait(false);
                    } else {
                        var forwarded = new StringBuilder(request[0] + " " + target.PathAndQuery + " HTTP/1.1\r\n");
                        foreach (string line in lines.Skip(1).Where(line => line.Length > 0)) {
                            if (line.StartsWith("Proxy-", StringComparison.OrdinalIgnoreCase) ||
                                line.StartsWith("Connection:", StringComparison.OrdinalIgnoreCase)) continue;
                            forwarded.Append(line).Append("\r\n");
                        }
                        byte[] bytes = Encoding.GetEncoding(28591).GetBytes(forwarded.Append("Connection: close\r\n\r\n").ToString());
                        await upstream.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
                    }
                    Task upload = stream.CopyToAsync(upstream);
                    Task download = upstream.CopyToAsync(stream);
                    await Task.WhenAny(upload, download).ConfigureAwait(false);
                    client.Close();
                    remote.Close();
                    try { await Task.WhenAll(upload, download).ConfigureAwait(false); }
                    catch (IOException) { }
                    catch (ObjectDisposedException) { }
                }
            }
        } catch (IOException) { }
        catch (SocketException) { }
        catch (ObjectDisposedException) { }
        catch (OperationCanceledException) { }
        catch (InvalidOperationException) { }
        catch (ArgumentException) { }
        finally {
            lock (sync) { sessions.Remove(client); }
            capacity.Release();
        }
    }

    private async Task<TcpClient> Connect(string host, int port, int index, CancellationToken token) {
        foreach (IPAddress address in await Dns.GetHostAddressesAsync(host).ConfigureAwait(false)) {
            token.ThrowIfCancellationRequested();
            if (!IsTunnelRoute(address, index)) continue;
            var remote = new TcpClient(AddressFamily.InterNetwork);
            try {
                using (token.Register(remote.Close)) {
                    if (index > 0)
                        remote.Client.SetSocketOption(SocketOptionLevel.IP, (SocketOptionName)31, IPAddress.HostToNetworkOrder(index));
                    await remote.ConnectAsync(address, port).ConfigureAwait(false);
                    return remote;
                }
            } catch (SocketException) { remote.Dispose(); }
            catch (ObjectDisposedException) { remote.Dispose(); }
        }
        return null;
    }

    private string PacScript() {
        return "function FindProxyForURL(url, host) {\n" +
            "  host = host.toLowerCase().replace(/\\.+$/, '');\n" +
            "  var domains = [" + string.Join(", ", Domains.Select(domain => "'" + domain + "'")) + "];\n" +
            "  for (var i = 0; i < domains.length; i++) {\n" +
            "    if (host === domains[i] || dnsDomainIs(host, '.' + domains[i])) return 'PROXY 127.0.0.1:" + ProxyPort + "';\n" +
            "  }\n  return 'DIRECT';\n}\n";
    }

    private static async Task<byte[]> ReadHeader(NetworkStream stream) {
        var buffer = new byte[16384];
        for (int count = 0; count < buffer.Length; count++) {
            // Leave any body or TLS bytes in the socket for the relay.
            if (await stream.ReadAsync(buffer, count, 1).ConfigureAwait(false) == 0) return null;
            if (count >= 3 && buffer[count - 3] == 13 && buffer[count - 2] == 10 &&
                buffer[count - 1] == 13 && buffer[count] == 10)
                return buffer.Take(count + 1).ToArray();
        }
        return null;
    }

    private static async Task Reply(NetworkStream stream, string status, string type, string body) {
        byte[] content = Encoding.UTF8.GetBytes(body);
        byte[] header = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Type: " + type +
            "\r\nContent-Length: " + content.Length + "\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(header, 0, header.Length).ConfigureAwait(false);
        await stream.WriteAsync(content, 0, content.Length).ConfigureAwait(false);
    }

    [DllImport("iphlpapi.dll")]
    private static extern uint GetBestInterface(uint address, out uint index);

    private static bool IsTunnelRoute(IPAddress address, int index) {
        if (address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(address)) return false;
        uint actual;
        return GetBestInterface(BitConverter.ToUInt32(address.GetAddressBytes(), 0), out actual) == 0 && actual == index;
    }

    public void Dispose() {
        lock (sync) {
            disposed = true;
            listener.Stop();
            foreach (TcpClient client in sessions) client.Close();
        }
    }

    internal static int SelfTest() {
        if (!Matches("WWW.ROBLOX.COM.") || !Matches("rbxcdn.com") || Matches("evilroblox.com") ||
            Matches("roblox.com.example.com")) return 1;
        using (var gate = new WebGate()) {
            int notices = 0;
            gate.Blocked += delegate { Interlocked.Increment(ref notices); };
            if (!gate.RejectsRoblox() || notices != 0) return 2;
            if (!gate.ProbeDenial("www.roblox.com", "") || notices != 1) return 3;
            if (!gate.ProbeDenial("ordinary.example", "") || notices != 1) return 4;
            return 0;
        }
    }

    internal bool RejectsRoblox() {
        return ProbeDenial("www.roblox.com", probeHeader + "\r\n");
    }

    private bool ProbeDenial(string host, string extraHeaders) {
        using (var client = new TcpClient()) {
            client.ReceiveTimeout = 4000;
            client.Connect(IPAddress.Loopback, ProxyPort);
            NetworkStream stream = client.GetStream();
            byte[] request = Encoding.ASCII.GetBytes("CONNECT " + host + ":443 HTTP/1.1\r\nHost: " +
                host + ":443\r\n" + extraHeaders + "\r\n");
            stream.Write(request, 0, request.Length);
            using (var reader = new StreamReader(stream))
                return reader.ReadLine() == "HTTP/1.1 403 Forbidden";
        }
    }
}
