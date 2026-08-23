using System.Text;

namespace SocketChat
{
    public enum MessageType
    {
        Hello,
        Message,
        PrivateMessage,
        Left,
        Ping,
        Pong,
        Peer
    }

    public sealed record ChatProtocolMessage(
        MessageType Type,
        string Name,
        string Text,
        string Host = "",
        int Port = 0);

    public static class ChatProtocol
    {
        private const string HelloPrefix = "HELLO|";
        private const string MessagePrefix = "MSG|";
        private const string PrivateMessagePrefix = "PRIV|";
        private const string LeftPrefix = "LEFT|";
        private const string PingMessage = "PING";
        private const string PongMessage = "PONG";
        private const string PeerPrefix = "PEER|";

        public static byte[] CreateHello(
            string name,
            string host,
            int port) =>
            Encoding.UTF8.GetBytes(
                $"{HelloPrefix}{name}|{host}|{port}");

        public static byte[] CreateMessage(
            string name,
            string text) =>
            Encoding.UTF8.GetBytes(
                $"{MessagePrefix}{name}|{text}");

        public static byte[] CreatePrivateMessage(
            string name,
            string text) =>
            Encoding.UTF8.GetBytes(
                $"{PrivateMessagePrefix}{name}|{text}");

        public static byte[] CreateLeft(
            string name) =>
            Encoding.UTF8.GetBytes(
                $"{LeftPrefix}{name}");

        public static byte[] CreatePing() =>
            Encoding.UTF8.GetBytes(PingMessage);

        public static byte[] CreatePong() =>
            Encoding.UTF8.GetBytes(PongMessage);

        public static byte[] CreatePeer(
            string name,
            string host,
            int port) =>
            Encoding.UTF8.GetBytes(
                $"{PeerPrefix}{name}|{host}|{port}");

        public static bool TryParse(
            byte[] payload,
            out ChatProtocolMessage? message)
        {
            var content = Encoding.UTF8.GetString(payload);

            if (content.StartsWith(
                    HelloPrefix,
                    StringComparison.Ordinal))
            {
                var values = content.Split('|', 4);

                if (values.Length != 4 ||
                    !int.TryParse(values[3], out var port))
                {
                    message = null;
                    return false;
                }

                message = new ChatProtocolMessage(
                    MessageType.Hello,
                    values[1],
                    string.Empty,
                    values[2],
                    port);

                return true;
            }

            if (content.StartsWith(
                    MessagePrefix,
                    StringComparison.Ordinal))
            {
                var values = content.Split('|', 3);

                if (values.Length != 3)
                {
                    message = null;
                    return false;
                }

                message = new ChatProtocolMessage(
                    MessageType.Message,
                    values[1],
                    values[2]);

                return true;
            }

            if (content.StartsWith(
                    PrivateMessagePrefix,
                    StringComparison.Ordinal))
            {
                var values = content.Split('|', 3);

                if (values.Length != 3)
                {
                    message = null;
                    return false;
                }

                message = new ChatProtocolMessage(
                    MessageType.PrivateMessage,
                    values[1],
                    values[2]);

                return true;
            }

            if (content.StartsWith(
                    LeftPrefix,
                    StringComparison.Ordinal))
            {
                message = new ChatProtocolMessage(
                    MessageType.Left,
                    content[LeftPrefix.Length..],
                    string.Empty);

                return true;
            }

            if (content.Equals(
                    PingMessage,
                    StringComparison.Ordinal))
            {
                message = new ChatProtocolMessage(
                    MessageType.Ping,
                    string.Empty,
                    string.Empty);

                return true;
            }

            if (content.Equals(
                    PongMessage,
                    StringComparison.Ordinal))
            {
                message = new ChatProtocolMessage(
                    MessageType.Pong,
                    string.Empty,
                    string.Empty);

                return true;
            }

            if (content.StartsWith(
                    PeerPrefix,
                    StringComparison.Ordinal))
            {
                var values = content.Split('|', 4);

                if (values.Length != 4 ||
                    !int.TryParse(values[3], out var port))
                {
                    message = null;
                    return false;
                }

                message = new ChatProtocolMessage(
                    MessageType.Peer,
                    values[1],
                    string.Empty,
                    values[2],
                    port);

                return true;
            }

            message = null;
            return false;
        }
    }
}