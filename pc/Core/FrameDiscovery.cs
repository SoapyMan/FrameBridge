using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace FrameBridge;

// Finds Frames on the local network and pairs with them without a password,
// through Valve's SteamOS devkit service, which runs on a Frame in Developer
// Mode (steamos-devkit-service, port 32000):
//   - it announces "<hostname>._steamos-devkit._tcp.local" over mDNS;
//   - GET /properties.json names the login user;
//   - POST /register with "ssh-rsa <key> <name>" asks for approval in the
//     headset (Steam Settings → Developer → Pair new host must be open), then
//     turns sshd on and adds the key to the user's authorized_keys.
// Frame Control (github.com/saphid/frame-control) showed the way; this is
// FrameBridge's own code.
static class FrameDiscovery
{
    public const int DevkitPort = 32000;
    const string Service = "_steamos-devkit._tcp.local";
    static readonly IPAddress Group = IPAddress.Parse("224.0.0.251");
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60), MaxResponseContentBufferSize = 64 * 1024 };

    // Anyone on the network can answer as a Frame, and these become arguments
    // of ssh: nothing but what a host and a user can really be called.
    public static bool IsName(string name) =>
        name.Length is > 0 and <= 253 && char.IsAsciiLetterOrDigit(name[0]) &&
        name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');
    public static bool IsUser(string name) =>
        name.Length is > 0 and <= 32 && (char.IsAsciiLetterOrDigit(name[0]) || name[0] == '_') &&
        name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');

    public sealed record Found(string Name, string Address);

    // Asks every IPv4 network for the devkit service and collects the
    // answers for `wait`. The query goes out from port 5353: the Frame
    // answers a query from any other port with nothing.
    public static async Task<List<Found>> FindAsync(TimeSpan wait)
    {
        var found = new List<Found>();
        var searches = LocalAddresses().Select(local => Task.Run(() => Search(local, wait, found))).ToArray();
        await Task.WhenAll(searches);
        lock (found)
        {
            return found.GroupBy(frame => frame.Address).Select(group => group.First()).ToList();
        }
    }

    static IEnumerable<IPAddress> LocalAddresses() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(card => card.OperationalStatus == OperationalStatus.Up && card.SupportsMulticast &&
                           card.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(card => card.GetIPProperties().UnicastAddresses)
            .Select(address => address.Address)
            .Where(address => address.AddressFamily == AddressFamily.InterNetwork);

    static void Search(IPAddress local, TimeSpan wait, List<Found> found)
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.ExclusiveAddressUse = false;
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            // Not to `local`: Linux gives a socket bound to one address no multicast.
            socket.Bind(new IPEndPoint(IPAddress.Any, 5353));
            socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, new MulticastOption(Group, local));
            socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, local.GetAddressBytes());
            socket.SendTo(Query(), new IPEndPoint(Group, 5353));
            var buffer = new byte[9000];
            var end = DateTime.UtcNow + wait;
            while (DateTime.UtcNow < end)
            {
                if (!socket.Poll(200_000, SelectMode.SelectRead))
                {
                    continue;
                }
                EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                var length = socket.ReceiveFrom(buffer, ref from);
                var sender = ((IPEndPoint)from).Address;
                if (sender.Equals(local) || Instance(buffer.AsSpan(0, length)) is not { } name)
                {
                    continue;
                }
                lock (found)
                {
                    found.Add(new Found(name, sender.ToString()));
                }
            }
        }
        catch (SocketException)
        {
            // A network that can't take multicast: the others still answer.
        }
    }

    // A PTR question for the service.
    static byte[] Query()
    {
        var packet = new List<byte> { 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0 }; // id, flags, 1 question
        foreach (var label in Service.Split('.'))
        {
            packet.Add((byte)label.Length);
            packet.AddRange(Encoding.ASCII.GetBytes(label));
        }
        packet.AddRange(new byte[] { 0, 0, 12, 0, 1 }); // end of name, PTR, IN
        return packet.ToArray();
    }

    // The instance ("frame") of a PTR answer for the service, if the packet has one.
    internal static string? Instance(ReadOnlySpan<byte> packet)
    {
        try
        {
            if (packet.Length < 12 || (packet[2] & 0x80) == 0)
            {
                return null; // not a response
            }
            int questions = packet[4] << 8 | packet[5];
            int records = (packet[6] << 8 | packet[7]) + (packet[8] << 8 | packet[9]) + (packet[10] << 8 | packet[11]);
            var at = 12;
            for (var i = 0; i < questions; ++i)
            {
                ReadName(packet, ref at);
                at += 4;
            }
            for (var i = 0; i < records; ++i)
            {
                var owner = ReadName(packet, ref at);
                int type = packet[at] << 8 | packet[at + 1];
                int size = packet[at + 8] << 8 | packet[at + 9];
                at += 10;
                if (type == 12 && owner.Equals(Service, StringComparison.OrdinalIgnoreCase))
                {
                    var data = at;
                    var target = ReadName(packet, ref data);
                    var suffix = "." + Service;
                    if (target.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    {
                        var name = target[..^suffix.Length];
                        return IsName(name) ? name : null;
                    }
                }
                at += size;
            }
        }
        catch (Exception error) when (error is IndexOutOfRangeException or ArgumentOutOfRangeException)
        {
            // Cut short or made up.
        }
        return null;
    }

    // A DNS name at `at`, following compression pointers; `at` moves past it.
    static string ReadName(ReadOnlySpan<byte> packet, ref int at)
    {
        var labels = new List<string>();
        var position = at;
        var jumped = false;
        for (var hops = 0; hops < 32; ++hops)
        {
            int length = packet[position];
            if (length == 0)
            {
                if (!jumped)
                {
                    at = position + 1;
                }
                return string.Join('.', labels);
            }
            if ((length & 0xC0) == 0xC0)
            {
                if (!jumped)
                {
                    at = position + 2;
                }
                jumped = true;
                position = (length & 0x3F) << 8 | packet[position + 1];
                continue;
            }
            labels.Add(Encoding.UTF8.GetString(packet.Slice(position + 1, length)));
            position += 1 + length;
        }
        throw new IndexOutOfRangeException();
    }

    static string Url(string host, string path) =>
        $"http://{(host.Contains(':') ? "[" + host + "]" : host)}:{DevkitPort}{path}";

    // The user the Frame logs in as, from its devkit service; null when the
    // service doesn't answer (Developer Mode off, or not a Frame).
    public static async Task<string?> LoginAsync(string host)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var text = await Http.GetStringAsync(Url(host, "/properties.json"), timeout.Token);
            using var json = JsonDocument.Parse(text);
            return json.RootElement.TryGetProperty("login", out var login) && login.GetString() is { } user && IsUser(user) ? user : "";
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    // One pairing request. Null when the Frame accepted it (approved in the
    // headset); otherwise the service's reason.
    public static async Task<string?> RegisterAsync(string host, string publicKey, string name)
    {
        var parts = publicKey.Split(' ');
        var body = $"ssh-rsa {parts[1]} {name}";
        try
        {
            using var response = await Http.PostAsync(Url(host, "/register"), new StringContent(body, Encoding.ASCII, "text/plain"));
            var text = await response.Content.ReadAsStringAsync();
            if (response.IsSuccessStatusCode)
            {
                return null;
            }
            // The hooks' output comes first; their verdict is the last JSON line.
            var line = text.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault(l => l.TrimStart().StartsWith('{'));
            if (line != null)
            {
                try
                {
                    using var json = JsonDocument.Parse(line);
                    if (json.RootElement.TryGetProperty("error", out var error))
                    {
                        return error.GetString() ?? text;
                    }
                }
                catch (JsonException)
                {
                }
            }
            return text.Trim().Length > 0 ? text.Trim() : $"HTTP {(int)response.StatusCode}";
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
        {
            return error.Message;
        }
    }
}
