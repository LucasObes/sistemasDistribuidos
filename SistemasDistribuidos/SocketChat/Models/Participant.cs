using System.Net.Sockets;
using System.Threading;

namespace SocketChat
{
    public sealed class Participant
    {
        private long _lastPongUtcTicks;

        public Participant(
            string name,
            Socket socket,
            bool isOutgoing,
            string host,
            int port)
        {
            Name = name;
            Socket = socket;
            IsOutgoing = isOutgoing;
            Host = host;
            Port = port;
            SendLock = new SemaphoreSlim(1, 1);
            MarkPong();
        }

        public string Name { get; }

        public Socket Socket { get; }

        public bool IsOutgoing { get; }

        public string Host { get; }

        public int Port { get; }

        public SemaphoreSlim SendLock { get; }

        public DateTime LastPongUtc =>
            new(Interlocked.Read(ref _lastPongUtcTicks), DateTimeKind.Utc);

        public string EndpointKey => KnownPeer.CreateEndpointKey(Host, Port);

        public void MarkPong()
        {
            Interlocked.Exchange(
                ref _lastPongUtcTicks,
                DateTime.UtcNow.Ticks);
        }

        public void DisposeSocket()
        {
            try
            {
                Socket.Shutdown(SocketShutdown.Both);
            }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }

            try
            {
                Socket.Dispose();
            }
            catch (ObjectDisposedException) { }
        }
    }
}
