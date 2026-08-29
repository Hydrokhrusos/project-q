using Godot;
using ProjectQ.Core;
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;

namespace ProjectQ.Net;

public sealed partial class WebRtcTransport : Node, IGameTransport
{
    private readonly RelayWebSocketTransport _relay;
    private bool _directAttempted;
    private readonly Dictionary<string, GodotObject> _peers = new();
    private readonly Dictionary<string, GodotObject> _channels = new();
    private readonly HashSet<string> _directOpen = new();

    public bool IsHost => _relay.IsHost;
    public string PeerId => _relay.PeerId;
    public string HostPeerId => _relay.HostPeerId;
    public string RoomCode => _relay.RoomCode;
    public bool IsOpen => _relay.IsOpen;

    public event Action<string>? PeerJoined;
    public event Action<string>? PeerLeft;
    public event Action<string, string, string>? MessageReceived;
    public event Action<string>? StatusChanged;
    public event Action<IReadOnlyList<ServerListing>>? ServerListReceived;
    public event Action<string>? RoomHosted;
    public event Action<string>? RoomJoined;

    public WebRtcTransport()
    {
        _relay = new RelayWebSocketTransport();
        WireRelayEvents();
    }

    public WebRtcTransport(string url)
    {
        _relay = new RelayWebSocketTransport(url);
        WireRelayEvents();
    }

    public override void _Process(double delta)
    {
        _relay.Poll();
        PollWebRtc();
    }

    public void HostRoom(MatchSettings settings)
    {
        TryAnnounceWebRtc();
        _relay.HostRoom(settings);
    }

    public void JoinRoom(string code)
    {
        TryAnnounceWebRtc();
        _relay.JoinRoom(code);
    }

    public void RequestServerList() => _relay.RequestServerList();

    public void Send(string toPeerId, string gameType, string payload)
    {
        if (TrySendDirect(toPeerId, gameType, payload))
            return;

        _relay.Send(toPeerId, gameType, payload);
    }

    public void Broadcast(string gameType, string payload)
    {
        var sentAnyDirect = false;
        foreach (var peerId in _channels.Keys)
            sentAnyDirect |= TrySendDirect(peerId, gameType, payload);

        if (!sentAnyDirect || _directOpen.Count < _channels.Count)
            _relay.Broadcast(gameType, payload);
    }

    public void Poll()
    {
        _relay.Poll();
        PollWebRtc();
    }

    public void Close() => _relay.Close();

    private void WireRelayEvents()
    {
        _relay.PeerJoined += id =>
        {
            PeerJoined?.Invoke(id);
            if (IsHost)
                CreatePeer(id, true);
        };
        _relay.PeerLeft += id => PeerLeft?.Invoke(id);
        _relay.MessageReceived += (from, type, payload) => MessageReceived?.Invoke(from, type, payload);
        _relay.StatusChanged += status => StatusChanged?.Invoke(status);
        _relay.ServerListReceived += rooms => ServerListReceived?.Invoke(rooms);
        _relay.RoomHosted += code =>
        {
            TryAnnounceWebRtc();
            RoomHosted?.Invoke(code);
        };
        _relay.RoomJoined += code =>
        {
            TryAnnounceWebRtc();
            RoomJoined?.Invoke(code);
        };
        _relay.SignalReceived += OnSignalReceived;
    }

    private void TryAnnounceWebRtc()
    {
        if (_directAttempted)
            return;

        _directAttempted = true;
        if (ClassDB.ClassExists("WebRTCPeerConnection"))
            StatusChanged?.Invoke("WebRTC available; relay remains fallback transport");
        else
            StatusChanged?.Invoke("WebRTC native class missing; using relay fallback");
    }

    private GodotObject? CreatePeer(string remotePeerId, bool initiator)
    {
        if (!ClassDB.ClassExists("WebRTCPeerConnection"))
            return null;

        if (_peers.TryGetValue(remotePeerId, out var existing))
            return existing;

        var peer = ClassDB.Instantiate("WebRTCPeerConnection").AsGodotObject();
        if (peer == null)
            return null;

        var iceServers = new Godot.Collections.Array
        {
            new Godot.Collections.Dictionary { ["urls"] = "stun:stun.l.google.com:19302" }
        };
        var config = new Godot.Collections.Dictionary { ["iceServers"] = iceServers };
        peer.Call("initialize", config);

        peer.Connect("session_description_created", Callable.From<string, string>((type, sdp) =>
        {
            peer.Call("set_local_description", type, sdp);
            SendSignal(remotePeerId, JsonSerializer.Serialize(new { kind = "session", sessionType = type, sdp }));
        }));
        peer.Connect("ice_candidate_created", Callable.From<string, int, string>((media, index, candidate) =>
        {
            SendSignal(remotePeerId, JsonSerializer.Serialize(new { kind = "candidate", media, index, candidate }));
        }));
        peer.Connect("data_channel_received", Callable.From<GodotObject>(channel => RegisterChannel(remotePeerId, channel)));

        _peers[remotePeerId] = peer;

        if (initiator)
        {
            var channel = peer.Call("create_data_channel", "game", new Godot.Collections.Dictionary()).AsGodotObject();
            if (channel != null)
                RegisterChannel(remotePeerId, channel);
            peer.Call("create_offer");
        }

        return peer;
    }

    private void RegisterChannel(string remotePeerId, GodotObject channel)
    {
        _channels[remotePeerId] = channel;
        StatusChanged?.Invoke($"WebRTC channel pending with {remotePeerId}");
    }

    private void SendSignal(string remotePeerId, string payload)
    {
        _relay.SendSignal(remotePeerId, payload);
    }

    private void OnSignalReceived(string fromPeerId, string payload)
    {
        var peer = CreatePeer(fromPeerId, false);
        if (peer == null || string.IsNullOrWhiteSpace(payload))
            return;

        using var doc = JsonDocument.Parse(payload);
        var root = doc.RootElement;
        var kind = root.GetProperty("kind").GetString() ?? "";
        if (kind == "session")
        {
            var sessionType = root.GetProperty("sessionType").GetString() ?? "";
            var sdp = root.GetProperty("sdp").GetString() ?? "";
            peer.Call("set_remote_description", sessionType, sdp);
            if (sessionType == "offer")
                peer.Call("create_answer");
        }
        else if (kind == "candidate")
        {
            peer.Call(
                "add_ice_candidate",
                root.GetProperty("media").GetString() ?? "",
                root.GetProperty("index").GetInt32(),
                root.GetProperty("candidate").GetString() ?? "");
        }
    }

    private void PollWebRtc()
    {
        foreach (var peer in _peers.Values)
            peer.Call("poll");

        foreach (var (peerId, channel) in _channels)
        {
            var state = channel.Call("get_ready_state").AsInt32();
            if (state == 1 && _directOpen.Add(peerId))
                StatusChanged?.Invoke($"WebRTC direct channel open with {peerId}");

            while (state == 1 && channel.Call("get_available_packet_count").AsInt32() > 0)
            {
                var bytes = channel.Call("get_packet").AsByteArray();
                var text = Encoding.UTF8.GetString(bytes);
                using var doc = JsonDocument.Parse(text);
                var root = doc.RootElement;
                MessageReceived?.Invoke(
                    peerId,
                    root.GetProperty("gameType").GetString() ?? "",
                    root.GetProperty("payload").GetString() ?? "");
            }
        }
    }

    private bool TrySendDirect(string toPeerId, string gameType, string payload)
    {
        if (!_channels.TryGetValue(toPeerId, out var channel))
            return false;

        if (channel.Call("get_ready_state").AsInt32() != 1)
            return false;

        var wire = JsonSerializer.Serialize(new { gameType, payload });
        channel.Call("put_packet", Encoding.UTF8.GetBytes(wire));
        return true;
    }
}
