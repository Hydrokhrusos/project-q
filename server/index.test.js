"use strict";

const assert = require("node:assert/strict");
const test = require("node:test");
const { createRelayServer } = require("./index.js");

async function start() {
  const app = createRelayServer({ roomTtlMs: 500 });
  await new Promise(resolve => app.server.listen(0, "127.0.0.1", resolve));
  const { port } = app.server.address();
  return { app, url: `ws://127.0.0.1:${port}` };
}

function openClient(url) {
  const ws = new WebSocket(url);
  const messages = [];
  ws.addEventListener("message", event => {
    messages.push(JSON.parse(event.data));
  });
  return new Promise(resolve => {
    ws.addEventListener("open", () => resolve({ ws, messages }));
  });
}

async function waitFor(messages, predicate) {
  const started = Date.now();
  while (Date.now() - started < 1500) {
    const found = messages.find(predicate);
    if (found)
      return found;
    await new Promise(resolve => setTimeout(resolve, 10));
  }
  assert.fail("timed out waiting for message");
}

test("hosts public and listed-private rooms", async () => {
  const { app, url } = await start();
  const publicHost = await openClient(url);
  const privateHost = await openClient(url);
  const browser = await openClient(url);

  publicHost.ws.send(JSON.stringify({
    type: "host_room",
    name: "Public Duel",
    isPrivate: false,
    maxPlayers: 8,
    botCount: 2,
    fragLimit: 25,
    timeLimitSeconds: 480
  }));
  privateHost.ws.send(JSON.stringify({
    type: "host_room",
    name: "Practice Lock",
    isPrivate: true,
    maxPlayers: 4,
    botCount: 3,
    fragLimit: 50,
    timeLimitSeconds: 0
  }));

  const hostedPublic = await waitFor(publicHost.messages, m => m.type === "room_hosted");
  await waitFor(privateHost.messages, m => m.type === "room_hosted");

  browser.ws.send(JSON.stringify({ type: "list_rooms" }));
  const rooms = await waitFor(browser.messages, m => m.type === "rooms");
  assert.equal(rooms.rooms.length, 2);
  const publicRoom = rooms.rooms.find(r => r.name === "Public Duel");
  const privateRoom = rooms.rooms.find(r => r.name === "Practice Lock");
  assert.equal(publicRoom.code, hostedPublic.code);
  assert.equal(publicRoom.canJoinFromBrowser, true);
  assert.equal(privateRoom.code, "");
  assert.equal(privateRoom.isPrivate, true);
  assert.equal(privateRoom.canJoinFromBrowser, false);

  publicHost.ws.close();
  privateHost.ws.close();
  browser.ws.close();
  await new Promise(resolve => app.server.close(resolve));
});

test("joins by code and relays game packets", async () => {
  const { app, url } = await start();
  const host = await openClient(url);
  const client = await openClient(url);

  host.ws.send(JSON.stringify({ type: "host_room", name: "Relay", isPrivate: false }));
  const hosted = await waitFor(host.messages, m => m.type === "room_hosted");

  client.ws.send(JSON.stringify({ type: "join_room", code: hosted.code }));
  const joined = await waitFor(client.messages, m => m.type === "room_joined");
  assert.equal(joined.hostId, hosted.peerId);
  await waitFor(host.messages, m => m.type === "peer_joined" && m.peerId === joined.peerId);

  client.ws.send(JSON.stringify({
    type: "relay",
    room: hosted.code,
    to: joined.hostId,
    gameType: "input",
    payload: "{\"MoveY\":1}"
  }));
  const relayed = await waitFor(host.messages, m => m.type === "relay" && m.gameType === "input");
  assert.equal(relayed.from, joined.peerId);
  assert.equal(relayed.payload, "{\"MoveY\":1}");

  host.ws.send(JSON.stringify({
    type: "relay",
    room: hosted.code,
    to: "*",
    gameType: "snapshot",
    payload: "{\"Tick\":10}"
  }));
  const snapshot = await waitFor(client.messages, m => m.type === "relay" && m.gameType === "snapshot");
  assert.equal(snapshot.from, hosted.peerId);

  host.ws.close();
  client.ws.close();
  await new Promise(resolve => app.server.close(resolve));
});
