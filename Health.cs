using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.IO;
using System.Net;
using System.Threading;

internal sealed class VpnClient {
    private static readonly Regex KnownClients = new Regex(
        @"^(Happ( - Proxy Utility)?|Hiddify( Next)?|WireGuard|Tailscale|Amnezia(VPN|WG)?|OpenVPN( Connect| GUI)?|Outline( Client)?|v2rayN|Clash( Verge( Rev)?)?|Incy|CryVPN|NekoBox|NekoRay|sing-box|Proton VPN|Mullvad VPN|Windscribe|AdGuard VPN|RiseupVPN|WARP|Cloudflare WARP)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private VpnClient(string name, string shortcut) { Name = name; Shortcut = shortcut; }
    internal string Name { get; private set; }
    private string Shortcut { get; set; }
    public override string ToString() { return Name; }

    internal static VpnClient[] Discover() {
        var found = new Dictionary<string, VpnClient>(StringComparer.OrdinalIgnoreCase);
        foreach (var location in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms }) {
            string folder = Environment.GetFolderPath(location);
            if (!Directory.Exists(folder)) continue;
            try {
                foreach (string file in Directory.EnumerateFiles(folder, "*.lnk", SearchOption.AllDirectories)) {
                    string name = Path.GetFileNameWithoutExtension(file);
                    if (KnownClients.IsMatch(name) && !found.ContainsKey(name)) found.Add(name, new VpnClient(name, file));
                }
            } catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return found.Values.OrderBy(client => client.Name != "Happ").ThenBy(client => client.Name).ToArray();
    }

    internal void Open() {
        if (!File.Exists(Shortcut)) throw new FileNotFoundException("Ярлык VPN перемещён или удалён.");
        string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        Process.Start(explorer, "\"" + Shortcut + "\"");
    }
}

internal static class Health {
    internal static string CheckWebsite(WebGate web, bool tunneled) {
        try {
            if (!tunneled)
                return web.RejectsRoblox() ?
                    "Сайт Roblox без TUN · запрос отклонён" : "Сайт Roblox · блокировка не подтвердилась";
            var request = (HttpWebRequest)WebRequest.Create("https://www.roblox.com/");
            request.Method = "HEAD";
            request.AllowAutoRedirect = false;
            request.Proxy = new WebProxy("http://127.0.0.1:" + web.ProxyPort);
            using (var limit = new Timer(delegate { request.Abort(); }, null, 12000, Timeout.Infinite))
            using (var response = (HttpWebResponse)request.GetResponse())
                return "Сайт Roblox через TUN · HTTP " + (int)response.StatusCode;
        } catch (WebException error) {
            using (WebResponse response = error.Response) {
                var http = response as HttpWebResponse;
                if (http != null) return "Сайт Roblox · HTTP " + (int)http.StatusCode;
            }
            return "Сайт Roblox · ответ через TUN не получен";
        } catch (IOException) {
            return "Сайт Roblox · локальный прокси не ответил";
        } catch (System.Net.Sockets.SocketException) {
            return "Сайт Roblox · локальный прокси недоступен";
        }
    }
}
