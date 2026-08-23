namespace SocketChat
{
    public sealed class KnownPeer
    {
        public KnownPeer(
            string host,
            int port,
            string? name = null)
        {
            Host = host;
            Port = port;
            Name = name;
        }

        public string Host { get; }

        public int Port { get; }

        public string? Name { get; }

        public string EndpointKey => CreateEndpointKey(Host, Port);

        public static string CreateEndpointKey(string host, int port) =>
            $"{host.Trim().ToLowerInvariant()}:{port}";

        public override string ToString() =>
            Name is null
                ? $"{Host}:{Port}"
                : $"{Name} ({Host}:{Port})";
    }
}
