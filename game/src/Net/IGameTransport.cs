using ProjectQ.Core;
using System;
using System.Collections.Generic;

namespace ProjectQ.Net;

public interface IGameTransport
{
    bool IsHost { get; }
    string PeerId { get; }
    string HostPeerId { get; }
    string RoomCode { get; }
    bool IsOpen { get; }

    event Action<string>? PeerJoined;
    event Action<string>? PeerLeft;
    event Action<string, string, string>? MessageReceived;
    event Action<string>? StatusChanged;
    event Action<IReadOnlyList<ServerListing>>? ServerListReceived;
    event Action<string>? RoomHosted;
    event Action<string>? RoomJoined;

    void Poll();
    void HostRoom(MatchSettings settings);
    void JoinRoom(string code);
    void RequestServerList();
    void Send(string toPeerId, string gameType, string payload);
    void Broadcast(string gameType, string payload);
    void Close();
}
