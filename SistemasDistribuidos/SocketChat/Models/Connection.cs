using System.Net;
using System.Net.Sockets;

namespace SocketChat
{
    public static class Connection
    {
        private static readonly TimeSpan ConnectTimeout =
            TimeSpan.FromSeconds(10);

        public static Socket CreateListener(int port)
        {
            var listener = new Socket(
                AddressFamily.InterNetwork,
                SocketType.Stream,
                ProtocolType.Tcp);

            listener.SetSocketOption(
                SocketOptionLevel.Socket,
                SocketOptionName.ReuseAddress,
                true);

            listener.Bind(new IPEndPoint(IPAddress.Any, port));
            listener.Listen(100);
            listener.NoDelay = true;

            return listener;
        }

        public static async Task<Socket> ConnectAsync(
            string host,
            int port,
            CancellationToken ct)
        {
            var socket = new Socket(
                AddressFamily.InterNetwork,
                SocketType.Stream,
                ProtocolType.Tcp)
            {
                NoDelay = true
            };

            Console.WriteLine($"Connecting to {host}:{port}...");

            try
            {
                using var timeout =
                    CancellationTokenSource.CreateLinkedTokenSource(ct);

                timeout.CancelAfter(ConnectTimeout);

                await socket.ConnectAsync(
                    host,
                    port,
                    timeout.Token);

                return socket;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
    }
}
