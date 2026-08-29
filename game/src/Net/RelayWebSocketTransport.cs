using Godot;
using ProjectQ.Core;
using System;
using System.Collections.Generic;
using System.Text.Json;

namespace ProjectQ.Net;

public sealed partial class RelayWebSocketTransport : Node, IGameTransport
{
    public bool IsHost { get; private set; }
    public string PeerId { get; private set; } = "";
    public string HostPeerId { get; private set; } = "host";
    public string RoomCode { get; private set; } = "";
    public bool IsOpen => _socket.GetReadyState() == WebSocketPeer.State.Open;

    public event Action<string>? PeerJoined;
    public event Action<string>? PeerLeft;
    public event Action<string, string, string>? MessageReceived;
    public event Action<string>? StatusChanged;
    public event Action<IReadOnlyList<ServerListing>>? ServerListReceived;
    public event Action<string>? RoomHosted;
    public event Action<string>? RoomJoined;
    public event Action<string, string>? SignalReceived;

    private readonly WebSocketPeer _socket = new();
    private readonly Queue<string> _sendQueue = new();
    private string _url = "ws://127.0.0.1:7777";
    private MatchSettings? _pendingHostSettings;
    private string _pendingJoinCode = "";
    private bool _requestedListOnOpen;
    private bool _connected;

    public RelayWebSocketTransport()
    {
    }

    public RelayWebSocketTransport(string url)
    {
        _url = url;
    }

    public void SetUrl(string url)
    {
        _url = string.IsNullOrWhiteSpace(url) ? "ws://127.0.0.1:7777" : url.Trim();
    }

    public override void _Process(double delta)
    {
        Poll();
    }

    public void Poll()
    {
        _socket.Poll();
        var state = _socket.GetReadyState();
        if (state == WebSocketPeer.State.Open)
        {
            if (!_connected)
            {
                _connected = true;
                StatusChanged?.Invoke("Relay connected");
                FlushInitialRequest();
            }

            while (_sendQueue.Count > 0)
                _socket.SendText(_sendQueue.Dequeue());

            while (_socket.GetAvailablePacketCount() > 0)
                HandleText(_socket.GetPacket().GetStringFromUtf8());
        }
        else if (state == WebSocketPeer.State.Closed && _connected)
        {
            _connected = false;
            StatusChanged?.Invoke("Relay closed");
        }
    }

    public void HostRoom(MatchSettings settings)
    {
        IsHost = true;
        _pendingHostSettings = settings;
        SetUrl(settings.RelayUrl);
        ConnectIfNeeded();
    }

    public void JoinRoom(string code)
    {
        IsHost = false;
        _pendingJoinCode = code.Trim().ToUpperInvariant();
        ConnectIfNeeded();
    }

    public void RequestServerList()
    {
        ConnectIfNeeded();
        if (IsOpen)
            QueueOrSend(JsonSerializer.Serialize(new { type = "list_rooms" }));
        else
            _requestedListOnOpen = true;
    }

    public void Send(string toPeerId, string gameType, string payload)
    {
        var json = JsonSerializer.Serialize(new
        {
            type = "relay",
            room = RoomCode,
            to = toPeerId,
            gameType,
            payload
        });
        QueueOrSend(json);
    }

    public void Broadcast(string gameType, string payload)
    {
        Send("*", gameType, payload);
    }

    public void SendSignal(string toPeerId, string payload)
    {
        var json = JsonSerializer.Serialize(new
        {
            type = "signal",
            room = RoomCode,
            to = toPeerId,
            payload
        });
        QueueOrSend(json);
    }

    public void Close()
    {
        _socket.Close();
        _connected = false;
    }

    private void ConnectIfNeeded()
    {
        var state = _socket.GetReadyState();
        if (state == WebSocketPeer.State.Open || state == WebSocketPeer.State.Connecting)
            return;

        var error = _socket.ConnectToUrl(_url);
        if (error != Error.Ok)
            StatusChanged?.Invoke($"Relay connection failed: {error}");
        else
            StatusChanged?.Invoke($"Connecting relay {_url}");
    }

    private void FlushInitialRequest()
    {
        if (_requestedListOnOpen)
        {
            _requestedListOnOpen = false;
            QueueOrSend(JsonSerializer.Serialize(new { type = "list_rooms" }));
        }

        if (_pendingHostSettings != null)
        {
            var s = _pendingHostSettings;
            _pendingHostSettings = null;
            QueueOrSend(JsonSerializer.Serialize(new
            {
                type = "host_room",
                name = s.ServerName,
                isPrivate = s.IsPrivate,
                maxPlayers = s.MaxPlayers,
                botCount = s.BotCount,
                fragLimit = s.FragLimit,
                timeLimitSeconds = s.TimeLimitSeconds
            }));
        }

        if (!string.IsNullOrWhiteSpace(_pendingJoinCode))
        {
            var code = _pendingJoinCode;
            _pendingJoinCode = "";
            QueueOrSend(JsonSerializer.Serialize(new { type = "join_room", code }));
        }
    }

    private void QueueOrSend(string json)
    {
        if (IsOpen)
            _socket.SendText(json);
        else
            _sendQueue.Enqueue(json);
    }

    private void HandleText(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var type = root.GetProperty("type").GetString() ?? "";

        switch (type)
        {
            case "hello":
                PeerId = root.GetProperty("peerId").GetString() ?? PeerId;
                break;
            case "room_hosted":
                RoomCode = root.GetProperty("code").GetString() ?? "";
                HostPeerId = PeerId;
                RoomHosted?.Invoke(RoomCode);
                StatusChanged?.Invoke($"Hosting {RoomCode}");
                break;
            case "room_joined":
                RoomCode = root.GetProperty("code").GetString() ?? "";
                HostPeerId = root.GetProperty("hostId").GetString() ?? "host";
                RoomJoined?.Invoke(RoomCode);
                StatusChanged?.Invoke($"Joined {RoomCode}");
                break;
            case "peer_joined":
                PeerJoined?.Invoke(root.GetProperty("peerId").GetString() ?? "");
                break;
            case "peer_left":
                PeerLeft?.Invoke(root.GetProperty("peerId").GetString() ?? "");
                break;
            case "rooms":
                ServerListReceived?.Invoke(ParseListings(root));
                break;
            case "relay":
                MessageReceived?.Invoke(
                    root.GetProperty("from").GetString() ?? "",
                    root.GetProperty("gameType").GetString() ?? "",
                    root.GetProperty("payload").GetString() ?? "");
                break;
            case "signal":
                var signalPayload = "";
                if (root.TryGetProperty("payload", out var payloadElement))
                    signalPayload = payloadElement.ValueKind == JsonValueKind.String ? payloadElement.GetString() ?? "" : payloadElement.GetRawText();
                SignalReceived?.Invoke(root.GetProperty("from").GetString() ?? "", signalPayload);
                break;
            case "error":
                StatusChanged?.Invoke(root.GetProperty("message").GetString() ?? "Relay error");
                break;
        }
    }

    private static IReadOnlyList<ServerListing> ParseListings(JsonElement root)
    {
        var result = new List<ServerListing>();
        if (!root.TryGetProperty("rooms", out var rooms) || rooms.ValueKind != JsonValueKind.Array)
            return result;

        foreach (var item in rooms.EnumerateArray())
        {
            result.Add(new ServerListing
            {
                Code = item.GetProperty("code").GetString() ?? "",
                Name = item.GetProperty("name").GetString() ?? "",
                IsPrivate = item.GetProperty("isPrivate").GetBoolean(),
                Players = item.GetProperty("players").GetInt32(),
                MaxPlayers = item.GetProperty("maxPlayers").GetInt32(),
                BotCount = item.GetProperty("botCount").GetInt32(),
                FragLimit = item.GetProperty("fragLimit").GetInt32(),
                TimeLimitSeconds = item.GetProperty("timeLimitSeconds").GetInt32(),
                CanJoinFromBrowser = item.GetProperty("canJoinFromBrowser").GetBoolean()
            });
        }

        return result;
    }
}
