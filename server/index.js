"use strict";

const crypto = require("node:crypto");
const http = require("node:http");
const { EventEmitter } = require("node:events");

const DEFAULT_PORT = Number(process.env.PORT || 7777);
const ROOM_TTL_MS = 30_000;

function createRelayServer(options = {}) {
  const clients = new Map();
  const rooms = new Map();
  const roomTtlMs = options.roomTtlMs || ROOM_TTL_MS;
  const now = options.now || (() => Date.now());

  const server = http.createServer((req, res) => {
    if (req.url === "/health") {
      res.writeHead(200, { "content-type": "application/json" });
      res.end(JSON.stringify({ ok: true, rooms: rooms.size, clients: clients.size }));
      return;
    }

    if (req.url === "/rooms") {
      cleanupRooms();
      res.writeHead(200, { "content-type": "application/json" });
      res.end(JSON.stringify({ rooms: listRooms() }));
      return;
    }

    res.writeHead(404, { "content-type": "application/json" });
    res.end(JSON.stringify({ error: "not_found" }));
  });

  server.on("upgrade", (req, socket) => {
    if ((req.headers.upgrade || "").toLowerCase() !== "websocket") {
      socket.destroy();
      return;
    }

    const key = req.headers["sec-websocket-key"];
    if (!key) {
      socket.destroy();
      return;
    }

    const accept = crypto
      .createHash("sha1")
      .update(`${key}258EAFA5-E914-47DA-95CA-C5AB0DC85B11`)
      .digest("base64");

    socket.write([
      "HTTP/1.1 101 Switching Protocols",
      "Upgrade: websocket",
      "Connection: Upgrade",
      `Sec-WebSocket-Accept: ${accept}`,
      "",
      ""
    ].join("\r\n"));

    const ws = new WebSocketConnection(socket);
    const client = {
      id: randomId("p"),
      ws,
      roomCode: "",
      isAlive: true
    };
    clients.set(client.id, client);
    send(client, { type: "hello", peerId: client.id });

    ws.on("message", text => {
      let message;
      try {
        message = JSON.parse(text);
      } catch {
        sendError(client, "invalid_json");
        return;
      }
      handleMessage(client, message);
    });

    ws.on("close", () => removeClient(client));
    ws.on("error", () => removeClient(client));
  });

  function handleMessage(client, message) {
    cleanupRooms();
    switch (message.type) {
      case "host_room":
        hostRoom(client, message);
        break;
      case "join_room":
        joinRoom(client, message);
        break;
      case "list_rooms":
        send(client, { type: "rooms", rooms: listRooms() });
        break;
      case "heartbeat":
        heartbeat(client);
        break;
      case "relay":
        relayGameMessage(client, message);
        break;
      case "signal":
        relaySignal(client, message);
        break;
      default:
        sendError(client, `unknown_type:${message.type}`);
        break;
    }
  }

  function hostRoom(client, message) {
    leaveRoom(client);
    const code = uniqueRoomCode();
    const room = {
      code,
      hostId: client.id,
      name: sanitizeString(message.name, "Project Q Arena", 48),
      isPrivate: Boolean(message.isPrivate),
      maxPlayers: clampInt(message.maxPlayers, 2, 16, 8),
      botCount: clampInt(message.botCount, 0, 15, 3),
      fragLimit: clampInt(message.fragLimit, 1, 999, 25),
      timeLimitSeconds: clampInt(message.timeLimitSeconds, 0, 7200, 480),
      peers: new Set([client.id]),
      lastHeartbeat: now()
    };
    rooms.set(code, room);
    client.roomCode = code;
    send(client, { type: "room_hosted", code, peerId: client.id });
  }

  function joinRoom(client, message) {
    const code = sanitizeCode(message.code);
    const room = rooms.get(code);
    if (!room) {
      sendError(client, "room_not_found");
      return;
    }
    if (room.peers.size >= room.maxPlayers) {
      sendError(client, "room_full");
      return;
    }

    leaveRoom(client);
    room.peers.add(client.id);
    room.lastHeartbeat = now();
    client.roomCode = code;
    send(client, { type: "room_joined", code, peerId: client.id, hostId: room.hostId });
    const host = clients.get(room.hostId);
    if (host)
      send(host, { type: "peer_joined", peerId: client.id });
  }

  function heartbeat(client) {
    const room = rooms.get(client.roomCode);
    if (room && room.hostId === client.id)
      room.lastHeartbeat = now();
  }

  function relayGameMessage(client, message) {
    const room = rooms.get(client.roomCode || message.room);
    if (!room || !room.peers.has(client.id)) {
      sendError(client, "not_in_room");
      return;
    }

    room.lastHeartbeat = now();
    const outgoing = {
      type: "relay",
      from: client.id,
      gameType: sanitizeString(message.gameType, "", 32),
      payload: typeof message.payload === "string" ? message.payload : JSON.stringify(message.payload ?? null)
    };

    deliver(room, client.id, message.to, outgoing);
  }

  function relaySignal(client, message) {
    const room = rooms.get(client.roomCode || message.room);
    if (!room || !room.peers.has(client.id)) {
      sendError(client, "not_in_room");
      return;
    }

    deliver(room, client.id, message.to, {
      type: "signal",
      from: client.id,
      payload: message.payload ?? null
    });
  }

  function deliver(room, fromId, to, payload) {
    if (to === "*" || to === undefined || to === null || to === "") {
      for (const peerId of room.peers) {
        if (peerId !== fromId)
          send(clients.get(peerId), payload);
      }
      return;
    }

    const targetId = to === "host" ? room.hostId : String(to);
    if (!room.peers.has(targetId)) {
      sendError(clients.get(fromId), "target_not_in_room");
      return;
    }
    send(clients.get(targetId), payload);
  }

  function listRooms() {
    return [...rooms.values()].map(room => ({
      code: room.isPrivate ? "" : room.code,
      name: room.name,
      isPrivate: room.isPrivate,
      players: room.peers.size,
      maxPlayers: room.maxPlayers,
      botCount: room.botCount,
      fragLimit: room.fragLimit,
      timeLimitSeconds: room.timeLimitSeconds,
      canJoinFromBrowser: !room.isPrivate
    }));
  }

  function leaveRoom(client) {
    const room = rooms.get(client.roomCode);
    if (!room)
      return;

    room.peers.delete(client.id);
    if (room.hostId === client.id) {
      for (const peerId of room.peers) {
        const peer = clients.get(peerId);
        if (peer) {
          peer.roomCode = "";
          send(peer, { type: "peer_left", peerId: client.id });
          sendError(peer, "host_left");
        }
      }
      rooms.delete(room.code);
    } else {
      const host = clients.get(room.hostId);
      if (host)
        send(host, { type: "peer_left", peerId: client.id });
    }
    client.roomCode = "";
  }

  function removeClient(client) {
    if (!clients.has(client.id))
      return;
    leaveRoom(client);
    clients.delete(client.id);
  }

  function cleanupRooms() {
    const cutoff = now() - roomTtlMs;
    for (const room of rooms.values()) {
      if (room.lastHeartbeat >= cutoff)
        continue;
      for (const peerId of room.peers) {
        const peer = clients.get(peerId);
        if (peer) {
          peer.roomCode = "";
          sendError(peer, "room_expired");
        }
      }
      rooms.delete(room.code);
    }
  }

  function uniqueRoomCode() {
    let code;
    do {
      code = crypto.randomBytes(4).toString("base64url").replace(/[^A-Z0-9]/gi, "").slice(0, 5).toUpperCase();
    } while (rooms.has(code) || code.length < 5);
    return code;
  }

  return {
    server,
    clients,
    rooms,
    listRooms,
    cleanupRooms
  };
}

class WebSocketConnection extends EventEmitter {
  constructor(socket) {
    super();
    this.socket = socket;
    this.buffer = Buffer.alloc(0);
    socket.on("data", chunk => this.consume(chunk));
    socket.on("close", () => this.emit("close"));
    socket.on("error", error => this.emit("error", error));
  }

  consume(chunk) {
    this.buffer = Buffer.concat([this.buffer, chunk]);
    while (this.buffer.length >= 2) {
      const first = this.buffer[0];
      const second = this.buffer[1];
      const opcode = first & 0x0f;
      let offset = 2;
      let length = second & 0x7f;

      if (length === 126) {
        if (this.buffer.length < offset + 2)
          return;
        length = this.buffer.readUInt16BE(offset);
        offset += 2;
      } else if (length === 127) {
        if (this.buffer.length < offset + 8)
          return;
        const bigLength = this.buffer.readBigUInt64BE(offset);
        if (bigLength > BigInt(Number.MAX_SAFE_INTEGER)) {
          this.close();
          return;
        }
        length = Number(bigLength);
        offset += 8;
      }

      const masked = (second & 0x80) !== 0;
      let mask;
      if (masked) {
        if (this.buffer.length < offset + 4)
          return;
        mask = this.buffer.subarray(offset, offset + 4);
        offset += 4;
      }

      if (this.buffer.length < offset + length)
        return;

      const payload = Buffer.from(this.buffer.subarray(offset, offset + length));
      this.buffer = this.buffer.subarray(offset + length);

      if (masked && mask) {
        for (let i = 0; i < payload.length; i++)
          payload[i] ^= mask[i % 4];
      }

      if (opcode === 0x8) {
        this.close();
        return;
      }
      if (opcode === 0x1)
        this.emit("message", payload.toString("utf8"));
      if (opcode === 0x9)
        this.sendFrame(0xA, payload);
    }
  }

  sendText(text) {
    this.sendFrame(0x1, Buffer.from(text, "utf8"));
  }

  sendFrame(opcode, payload) {
    if (this.socket.destroyed)
      return;

    let header;
    if (payload.length < 126) {
      header = Buffer.from([0x80 | opcode, payload.length]);
    } else if (payload.length <= 0xffff) {
      header = Buffer.alloc(4);
      header[0] = 0x80 | opcode;
      header[1] = 126;
      header.writeUInt16BE(payload.length, 2);
    } else {
      header = Buffer.alloc(10);
      header[0] = 0x80 | opcode;
      header[1] = 127;
      header.writeBigUInt64BE(BigInt(payload.length), 2);
    }
    this.socket.write(Buffer.concat([header, payload]));
  }

  close() {
    if (!this.socket.destroyed)
      this.socket.end();
  }
}

function send(client, message) {
  if (!client || !client.ws)
    return;
  client.ws.sendText(JSON.stringify(message));
}

function sendError(client, message) {
  send(client, { type: "error", message });
}

function randomId(prefix) {
  return `${prefix}_${crypto.randomBytes(6).toString("hex")}`;
}

function sanitizeCode(value) {
  return String(value || "").trim().toUpperCase().replace(/[^A-Z0-9]/g, "").slice(0, 8);
}

function sanitizeString(value, fallback, maxLength) {
  const clean = String(value || fallback).replace(/[\r\n\t]/g, " ").trim();
  return clean.slice(0, maxLength) || fallback;
}

function clampInt(value, min, max, fallback) {
  const number = Number.parseInt(value, 10);
  if (!Number.isFinite(number))
    return fallback;
  return Math.max(min, Math.min(max, number));
}

if (require.main === module) {
  const { server } = createRelayServer();
  server.listen(DEFAULT_PORT, () => {
    console.log(`Project Q relay listening on ws://127.0.0.1:${DEFAULT_PORT}`);
  });
}

module.exports = {
  createRelayServer,
  WebSocketConnection
};
