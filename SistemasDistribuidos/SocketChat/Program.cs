using SocketChat;
using System.Net.Sockets;

if (args.Length < 3)
{
    PrintUsage();
    return 1;
}

using var cts = new CancellationTokenSource();

Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

try
{
    var port = ReadPort(args[0]);
    var name = ReadText(args[1], "name");
    var advertiseHost = ReadText(args[2], "advertise host");
    var knownPeers = ReadKnownPeers(args, 3);

    using var listener = Connection.CreateListener(port);

    var session = new ChatSession(
        name,
        advertiseHost,
        port,
        listener,
        knownPeers);

    await session.RunAsync(cts.Token);

    return 0;
}
catch (OperationCanceledException)
{
    Console.WriteLine("Cancelled.");
    return 0;
}
catch (SocketException ex)
{
    Console.Error.WriteLine(
        $"Socket error: {ex.SocketErrorCode} - {ex.Message}");
    return 1;
}
catch (Exception ex)
{
    Console.Error.WriteLine(
        $"Error: {ex.Message}");
    return 1;
}

static int ReadPort(string value)
{
    if (!int.TryParse(value, out var port) ||
        port < 1 ||
        port > 65535)
    {
        throw new ArgumentException(
            $"Invalid port '{value}'.");
    }

    return port;
}

static string ReadText(
    string value,
    string description)
{
    if (string.IsNullOrWhiteSpace(value))
    {
        throw new ArgumentException(
            $"Invalid {description}.");
    }

    return value;
}

static IReadOnlyCollection<KnownPeer> ReadKnownPeers(
    string[] args,
    int startIndex)
{
    var peers = new List<KnownPeer>();

    for (var i = startIndex; i < args.Length; i++)
    {
        var value = args[i];
        var separatorIndex = value.LastIndexOf(':');

        if (separatorIndex <= 0 ||
            separatorIndex >= value.Length - 1)
        {
            throw new ArgumentException(
                $"Invalid peer '{value}'. Expected host:port.");
        }

        var host = value[..separatorIndex];
        var port = ReadPort(
            value[(separatorIndex + 1)..]);

        peers.Add(new KnownPeer(host, port));
    }

    return peers;
}

static void PrintUsage()
{
    Console.WriteLine("""
        SocketChat - Distributed Chat

        Usage:
          chat <port> <name> <advertise-host> [known-peer...]

        Known peer format:
          host:port

        Example:
          chat 9000 alice 127.0.0.1 127.0.0.1:9001 127.0.0.1:9002

          chat 9001 bob 127.0.0.1 127.0.0.1:9000 127.0.0.1:9002

          chat 9002 carlos 127.0.0.1 127.0.0.1:9000 127.0.0.1:9001

        Commands:
          /list
          /msg <name> <message>
          /quit
        """);
}
