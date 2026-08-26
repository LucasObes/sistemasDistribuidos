using System.Collections.Concurrent;
using System.Net.Sockets;

namespace SocketChat
{
    public sealed class ChatSession
    {
        private const string QuitCommand = "/quit";
        private const string ListParticipantsCommand = "/list";
        private const string PrivateMessageCommand = "/msg";

        private static readonly TimeSpan HandshakeTimeout =
            TimeSpan.FromSeconds(10);

        private static readonly TimeSpan SendTimeout =
            TimeSpan.FromSeconds(10);

        private static readonly TimeSpan HeartbeatInterval =
            TimeSpan.FromSeconds(5);

        private static readonly TimeSpan HeartbeatTimeout =
            TimeSpan.FromSeconds(15);

        private readonly string _name;
        private readonly string _advertiseHost;
        private readonly int _listenPort;
        private readonly Socket _listener;

        private readonly ConcurrentDictionary<string, Participant> _participants =
            new(StringComparer.OrdinalIgnoreCase);

        private readonly ConcurrentDictionary<string, KnownPeer> _knownPeers =
            new(StringComparer.OrdinalIgnoreCase);

        private readonly ConcurrentDictionary<string, byte> _connectionAttempts =
            new(StringComparer.OrdinalIgnoreCase);

        private readonly SemaphoreSlim _discoveryLock =
            new(1, 1);

        public ChatSession(
            string name,
            string advertiseHost,
            int listenPort,
            Socket listener,
            IEnumerable<KnownPeer> knownPeers)
        {
            _name = name;
            _advertiseHost = advertiseHost;
            _listenPort = listenPort;
            _listener = listener;

            foreach (var peer in knownPeers)
            {
                AddKnownPeer(peer);
            }
        }

        public async Task RunAsync(CancellationToken ct)
        {
            Console.WriteLine($"Listening on {_listener.LocalEndPoint}.");
            Console.WriteLine($"You are '{_name}'.");
            Console.WriteLine($"Advertised endpoint: {_advertiseHost}:{_listenPort}");
            Console.WriteLine($"Type {QuitCommand} to leave.");
            Console.WriteLine($"Type {ListParticipantsCommand} to list participants.");
            Console.WriteLine($"Type {PrivateMessageCommand} <name> <message> for a private message.");
            Console.WriteLine();

            using var session =
                CancellationTokenSource.CreateLinkedTokenSource(ct);

            var acceptTask = AcceptLoopAsync(session.Token);
            var discoveryTask = ConnectToKnownPeersAsync(session.Token);
            var heartbeatTask = HeartbeatLoopAsync(session.Token);
            var sendTask = SendLoopAsync(session.Token);

            try
            {
                await Task.WhenAny(
                    acceptTask,
                    discoveryTask,
                    heartbeatTask,
                    sendTask);
            }
            finally
            {
                session.Cancel();

                try
                {
                    _listener.Close();
                }
                catch { }

                await LeaveAsync();
                RemoveAllParticipants();

                try
                {
                    await Task.WhenAll(
                        acceptTask,
                        discoveryTask,
                        heartbeatTask,
                        sendTask);
                }
                catch (OperationCanceledException) { }
            }

            Console.WriteLine("Session closed.");
        }

        private async Task AcceptLoopAsync(CancellationToken ct)
        {
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    var socket = await _listener.AcceptAsync(ct);
                    socket.NoDelay = true;

                    _ = HandleIncomingConnectionAsync(socket, ct);
                }
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
            catch (Exception ex)
            {
                Console.Error.WriteLine(
                   $"[accept failed: {ex.GetType().Name} - {ex.Message}]");
            }
        }

        private async Task ConnectToKnownPeersAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                var peers = _knownPeers.Values.ToArray();

                foreach (var peer in peers)
                {
                    if (ct.IsCancellationRequested)
                    {
                        return;
                    }

                    _ = EnsureConnectionAsync(peer, ct);
                }

                try
                {
                    await Task.Delay(
                        TimeSpan.FromSeconds(1),
                        ct);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }

        private async Task EnsureConnectionAsync(
            KnownPeer peer,
            CancellationToken ct)
        {
            if (IsSelf(peer) ||
                HasParticipantEndpoint(peer.EndpointKey))
            {
                return;
            }

            if (!_connectionAttempts.TryAdd(peer.EndpointKey, 0))
            {
                return;
            }

            try
            {
                var socket = await Connection.ConnectAsync(
                    peer.Host,
                    peer.Port,
                    ct);

                await RegisterOutgoingConnectionAsync(
                    socket,
                    ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(
                    $"[connection to {peer} failed: {ex.GetType().Name} - {ex.Message}]");
            }
            finally
            {
                _connectionAttempts.TryRemove(
                    peer.EndpointKey,
                    out _);
            }
        }

        private async Task HandleIncomingConnectionAsync(
            Socket socket,
            CancellationToken ct)
        {
            try
            {
                var hello = await ReadHelloAsync(
                    socket,
                    ct);

                await WriteHelloAsync(
                    socket,
                    ct);

                AddKnownPeer(new KnownPeer(
                    hello.Host,
                    hello.Port,
                    hello.Name));

                if (!TryRegisterParticipant(
                        hello.Name,
                        hello.Host,
                        hello.Port,
                        socket,
                        false,
                        out var participant))
                {
                    return;
                }

                Console.WriteLine(
                    $"[{participant.Name} joined the conversation]");

                await SendKnownPeersAsync(
                    participant,
                    ct);

                await BroadcastPeerAsync(
                    participant.Name,
                    participant.Host,
                    participant.Port,
                    participant,
                    ct);

                _ = ReceiveLoopAsync(
                    participant,
                    ct);
            }
            catch (OperationCanceledException)
            {
                SafeDispose(socket);
            }
            catch (Exception ex)
            {
                SafeDispose(socket);

                Console.Error.WriteLine(
                    $"[incoming connection failed: {ex.GetType().Name} - {ex.Message}]");
            }
        }

        private async Task RegisterOutgoingConnectionAsync(
            Socket socket,
            CancellationToken ct)
        {
            try
            {
                await WriteHelloAsync(
                    socket,
                    ct);

                var hello = await ReadHelloAsync(
                    socket,
                    ct);

                AddKnownPeer(new KnownPeer(
                    hello.Host,
                    hello.Port,
                    hello.Name));

                if (!TryRegisterParticipant(
                        hello.Name,
                        hello.Host,
                        hello.Port,
                        socket,
                        true,
                        out var participant))
                {
                    return;
                }

                Console.WriteLine(
                    $"[{participant.Name} joined the conversation]");

                await SendKnownPeersAsync(
                    participant,
                    ct);

                await BroadcastPeerAsync(
                    participant.Name,
                    participant.Host,
                    participant.Port,
                    participant,
                    ct);

                _ = ReceiveLoopAsync(
                    participant,
                    ct);
            }
            catch
            {
                SafeDispose(socket);
                throw;
            }
        }

        private async Task WriteHelloAsync(
            Socket socket,
            CancellationToken ct)
        {
            using var timeout =
                CancellationTokenSource.CreateLinkedTokenSource(ct);

            timeout.CancelAfter(HandshakeTimeout);

            await Frames.WriteAsync(
                socket,
                ChatProtocol.CreateHello(
                    _name,
                    _advertiseHost,
                    _listenPort),
                timeout.Token);
        }

        private async Task<ChatProtocolMessage> ReadHelloAsync(
            Socket socket,
            CancellationToken ct)
        {
            using var timeout =
                CancellationTokenSource.CreateLinkedTokenSource(ct);

            timeout.CancelAfter(HandshakeTimeout);

            var frame = await Frames.ReadAsync(
                socket,
                timeout.Token);

            if (frame is null)
            {
                throw new EndOfStreamException(
                    "Peer closed the connection during handshake.");
            }

            if (!ChatProtocol.TryParse(
                    frame,
                    out var message) ||
                message is null ||
                message.Type != MessageType.Hello ||
                string.IsNullOrWhiteSpace(message.Name) ||
                string.IsNullOrWhiteSpace(message.Host) ||
                message.Port <= 0)
            {
                throw new InvalidDataException(
                    "Invalid HELLO message.");
            }

            ValidatePeerName(message.Name);

            return message;
        }

        private bool TryRegisterParticipant(
            string remoteName,
            string host,
            int port,
            Socket socket,
            bool isOutgoing,
            out Participant participant)
        {
            participant = new Participant(
                remoteName,
                socket,
                isOutgoing,
                host,
                port);

            var expectedDirection =
                string.Compare(
                    _name,
                    remoteName,
                    StringComparison.OrdinalIgnoreCase) < 0;

            while (true)
            {
                if (_participants.TryAdd(
                        remoteName,
                        participant))
                {
                    return true;
                }

                if (!_participants.TryGetValue(
                        remoteName,
                        out var existing))
                {
                    continue;
                }

                if (existing.IsOutgoing == expectedDirection)
                {
                    participant.DisposeSocket();
                    return false;
                }

                if (_participants.TryUpdate(
                        remoteName,
                        participant,
                        existing))
                {
                    existing.DisposeSocket();
                    return true;
                }
            }
        }

        private async Task ReceiveLoopAsync(
            Participant participant,
            CancellationToken ct)
        {
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    var frame = await Frames.ReadAsync(
                        participant.Socket,
                        ct);

                    if (frame is null)
                    {
                        await RemoveParticipantAsync(
                            participant,
                            announce: true);

                        return;
                    }

                    if (!ChatProtocol.TryParse(
                            frame,
                            out var message) ||
                        message is null)
                    {
                        Console.WriteLine(
                            $"[invalid message received from {participant.Name}]");

                        continue;
                    }

                    await ProcessIncomingMessageAsync(
                        participant,
                        message,
                        ct);
                }
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
            catch (Exception ex)
            {
                Console.Error.WriteLine(
                    $"[{participant.Name} receive failed: {ex.GetType().Name} - {ex.Message}]");

                await RemoveParticipantAsync(
                    participant,
                    announce: true);
            }
        }

        private async Task ProcessIncomingMessageAsync(
            Participant participant,
            ChatProtocolMessage message,
            CancellationToken ct)
        {
            switch (message.Type)
            {
                case MessageType.Message:
                    Console.WriteLine(
                        $"{message.Name}: {message.Text}");
                    break;

                case MessageType.PrivateMessage:
                    Console.WriteLine(
                        $"[private] {message.Name}: {message.Text}");
                    break;

                case MessageType.Left:
                    RemoveKnownPeer(participant);

                    await RemoveParticipantAsync(
                        participant,
                        announce: false);

                    Console.WriteLine(
                        $"[{message.Name} left the conversation]");
                    break;

                case MessageType.Ping:
                    await SendToParticipantAsync(
                        participant,
                        ChatProtocol.CreatePong(),
                        ct);
                    break;

                case MessageType.Pong:
                    participant.MarkPong();
                    break;

                case MessageType.Peer:
                    await ProcessDiscoveredPeerAsync(
                        participant,
                        message,
                        ct);
                    break;
            }
        }

        private async Task ProcessDiscoveredPeerAsync(
            Participant source,
            ChatProtocolMessage message,
            CancellationToken ct)
        {
            if (message.Name.Equals(
                    _name,
                    StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var peer = new KnownPeer(
                message.Host,
                message.Port,
                message.Name);

            var added = AddKnownPeer(peer);

            if (!added)
            {
                return;
            }

            await BroadcastPeerAsync(
                peer.Name ?? string.Empty,
                peer.Host,
                peer.Port,
                source,
                ct);

            _ = EnsureConnectionAsync(
                peer,
                ct);
        }

        private async Task SendLoopAsync(CancellationToken ct)
        {
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    var line = await Task.Run(
                        Console.ReadLine,
                        ct);

                    if (line is null)
                    {
                        await LeaveAsync();
                        return;
                    }

                    line = line.Trim();

                    if (line.Length == 0)
                    {
                        continue;
                    }

                    if (line.Equals(
                            QuitCommand,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        await LeaveAsync();
                        return;
                    }

                    if (line.Equals(
                            ListParticipantsCommand,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        PrintParticipants();
                        continue;
                    }

                    if (line.StartsWith(
                            PrivateMessageCommand,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        await SendPrivateMessageAsync(
                            line,
                            ct);

                        continue;
                    }

                    BroadcastMessage(
                        line,
                        ct);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Console.Error.WriteLine(
                    $"[send failed: {ex.GetType().Name} - {ex.Message}]");
            }
        }

        private void BroadcastMessage(
            string text,
            CancellationToken ct)
        {
            var payload =
                ChatProtocol.CreateMessage(
                    _name,
                    text);

            if (!IsWithinFrameLimit(payload))
            {
                return;
            }

            // O envio nao e aguardado: um participante que parou de consumir
            // nao pode atrasar a entrega para os demais nem travar a digitacao.
            foreach (var participant in _participants.Values)
            {
                _ = SendToParticipantAndHandleFailureAsync(
                    participant,
                    payload,
                    ct);
            }
        }

        private async Task SendPrivateMessageAsync(
            string line,
            CancellationToken ct)
        {
            var parts = line.Split(
                ' ',
                3,
                StringSplitOptions.RemoveEmptyEntries);

            if (parts.Length < 3)
            {
                Console.WriteLine(
                    "Usage: /msg <participant> <message>");

                return;
            }

            var destinationName = parts[1];
            var text = parts[2];

            if (!_participants.TryGetValue(
                    destinationName,
                    out var participant))
            {
                Console.WriteLine(
                    $"Participant '{destinationName}' not found.");

                return;
            }

            var payload =
                ChatProtocol.CreatePrivateMessage(
                    _name,
                    text);

            if (!IsWithinFrameLimit(payload))
            {
                return;
            }

            await SendToParticipantAndHandleFailureAsync(
                participant,
                payload,
                ct);
        }

        private static bool IsWithinFrameLimit(byte[] payload)
        {
            if (payload.Length <= Frames.MaxFrameSize)
            {
                return true;
            }

            Console.WriteLine(
                $"Message is too long: {payload.Length} bytes, the limit is {Frames.MaxFrameSize} bytes. Nothing was sent.");

            return false;
        }

        private async Task BroadcastPeerAsync(
            string name,
            string host,
            int port,
            Participant? excluded,
            CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            var payload =
                ChatProtocol.CreatePeer(
                    name,
                    host,
                    port);

            var tasks = _participants.Values
                .Where(participant =>
                    excluded is null ||
                    !ReferenceEquals(participant, excluded))
                .Select(participant =>
                    SendToParticipantAndHandleFailureAsync(
                        participant,
                        payload,
                        ct))
                .ToArray();

            await Task.WhenAll(tasks);
        }

        private async Task SendKnownPeersAsync(
            Participant participant,
            CancellationToken ct)
        {
            var peers = _knownPeers.Values.ToArray();

            foreach (var peer in peers)
            {
                if (string.IsNullOrWhiteSpace(peer.Name))
                {
                    continue;
                }

                if (peer.Name.Equals(
                        participant.Name,
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                await SendToParticipantAndHandleFailureAsync(
                    participant,
                    ChatProtocol.CreatePeer(
                        peer.Name,
                        peer.Host,
                        peer.Port),
                    ct);
            }

            await SendToParticipantAndHandleFailureAsync(
                participant,
                ChatProtocol.CreatePeer(
                    _name,
                    _advertiseHost,
                    _listenPort),
                ct);
        }

        private async Task SendToParticipantAndHandleFailureAsync(
            Participant participant,
            byte[] payload,
            CancellationToken ct)
        {
            try
            {
                await SendToParticipantAsync(
                    participant,
                    payload,
                    ct);
            }
            catch (TimeoutException)
            {
                await RemoveParticipantAsync(
                    participant,
                    announce: true);
            }
            catch (SocketException)
            {
                await RemoveParticipantAsync(
                    participant,
                    announce: true);
            }
            catch (EndOfStreamException)
            {
                await RemoveParticipantAsync(
                    participant,
                    announce: true);
            }
            catch (ObjectDisposedException)
            {
                await RemoveParticipantAsync(
                    participant,
                    announce: true);
            }
            catch (ArgumentException ex)
            {
                // O envio nao e aguardado por quem chama, entao um payload
                // invalido precisa ser reportado aqui em vez de virar uma
                // excecao silenciosa. A conexao continua valida.
                Console.Error.WriteLine(
                    $"[message to {participant.Name} was not sent: {ex.Message}]");
            }
        }

        private async Task SendToParticipantAsync(
            Participant participant,
            byte[] payload,
            CancellationToken ct)
        {
            await participant.SendLock.WaitAsync(ct);

            try
            {
                using var timeout =
                    CancellationTokenSource.CreateLinkedTokenSource(ct);

                timeout.CancelAfter(SendTimeout);

                try
                {
                    await Frames.WriteAsync(
                        participant.Socket,
                        payload,
                        timeout.Token);
                }
                catch (OperationCanceledException)
                    when (!ct.IsCancellationRequested &&
                          timeout.IsCancellationRequested)
                {
                    throw new TimeoutException(
                        $"Send to '{participant.Name}' exceeded {SendTimeout.TotalSeconds} seconds.");
                }
            }
            finally
            {
                participant.SendLock.Release();
            }
        }

        private async Task HeartbeatLoopAsync(CancellationToken ct)
        {
            try
            {
                using var timer = new PeriodicTimer(
                    HeartbeatInterval);

                while (await timer.WaitForNextTickAsync(ct))
                {
                    var participants =
                        _participants.Values.ToArray();

                    var now = DateTime.UtcNow;

                    var tasks = participants
                        .Select(async participant =>
                        {
                            if (now - participant.LastPongUtc >
                                HeartbeatTimeout)
                            {
                                await RemoveParticipantAsync(
                                    participant,
                                    announce: true);

                                return;
                            }

                            await SendToParticipantAndHandleFailureAsync(
                                participant,
                                ChatProtocol.CreatePing(),
                                ct);
                        })
                        .ToArray();

                    await Task.WhenAll(tasks);
                }
            }
            catch (OperationCanceledException) { }
        }

        private void RemoveKnownPeer(Participant participant)
        {
            // Saida limpa: o peer avisou que esta saindo, entao paramos de
            // tentar reconectar. Se ele voltar, quem reconecta e ele, e a
            // malha se recompoe pelo handshake.
            _knownPeers.TryRemove(
                participant.EndpointKey,
                out _);
        }

        private bool AddKnownPeer(KnownPeer peer)
        {
            if (IsSelf(peer))
            {
                return false;
            }

            return _knownPeers.TryAdd(
                peer.EndpointKey,
                peer);
        }

        private bool IsSelf(KnownPeer peer)
        {
            return peer.Port == _listenPort &&
                   peer.Host.Equals(
                       _advertiseHost,
                       StringComparison.OrdinalIgnoreCase);
        }

        private bool HasParticipantEndpoint(
            string endpointKey)
        {
            return _participants.Values.Any(
                participant => participant.EndpointKey.Equals(
                    endpointKey,
                    StringComparison.OrdinalIgnoreCase));
        }

        private void PrintParticipants()
        {
            var names = _participants.Keys
                .OrderBy(
                    name => name,
                    StringComparer.OrdinalIgnoreCase)
                .ToArray();

            Console.WriteLine();
            Console.WriteLine("Participants:");

            if (names.Length == 0)
            {
                Console.WriteLine("  [none]");
            }
            else
            {
                foreach (var name in names)
                {
                    Console.WriteLine($"  {name}");
                }
            }

            Console.WriteLine();
        }

        private async Task RemoveParticipantAsync(
            Participant participant,
            bool announce)
        {
            if (!_participants.TryGetValue(
                    participant.Name,
                    out var current) ||
                !ReferenceEquals(
                    current,
                    participant))
            {
                return;
            }

            if (!_participants.TryRemove(
                    participant.Name,
                    out var removed))
            {
                return;
            }

            removed.DisposeSocket();

            if (announce)
            {
                Console.WriteLine(
                    $"[{participant.Name} left the conversation]");
            }

            await Task.CompletedTask;
        }

        private async Task LeaveAsync()
        {
            var participants =
                _participants.Values.ToArray();

            var payload =
                ChatProtocol.CreateLeft(_name);

            var tasks = participants
                .Select(participant =>
                    SendToParticipantAndHandleFailureAsync(
                        participant,
                        payload,
                        CancellationToken.None))
                .ToArray();

            await Task.WhenAll(tasks);
        }

        private void RemoveAllParticipants()
        {
            var participants =
                _participants.Values.ToArray();

            _participants.Clear();

            foreach (var participant in participants)
            {
                participant.DisposeSocket();
            }
        }

        private static void ValidatePeerName(string name)
        {
            if (name.Contains('|'))
            {
                throw new InvalidDataException(
                    "Participant name cannot contain '|'.");
            }
        }

        private static void SafeDispose(Socket socket)
        {
            try
            {
                socket.Dispose();
            }
            catch (ObjectDisposedException) { }
        }
    }
}