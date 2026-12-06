import test from "node:test";
import assert from "node:assert/strict";
import { HubConnectionState } from "@microsoft/signalr";
import {
  CONTROL_TOWER_EVENT_NAME,
  CONTROL_TOWER_HUB_URL,
  createControlTowerConnection,
  createControlTowerRealtimeManager,
} from "./control-tower-connection.ts";

test("control tower hub URL and event name match backend contract", () => {
  assert.ok(CONTROL_TOWER_HUB_URL.endsWith("/hubs/control-tower"));
  assert.equal(CONTROL_TOWER_EVENT_NAME, "OperationalUpdate");
});

test("createControlTowerConnection builds a SignalR HubConnection cleanly", () => {
  const conn = createControlTowerConnection();
  assert.equal(typeof conn.start, "function");
  assert.equal(typeof conn.stop, "function");
  assert.equal(typeof conn.on, "function");
  assert.equal(typeof conn.off, "function");
});

function createFakeConnection(options = { failStart: false }) {
  let state = HubConnectionState.Disconnected;
  let startCount = 0;
  let stopCount = 0;
  let resolveStart = null;
  const handlers = new Map();

  const conn = {
    get state() {
      return state;
    },
    on(name, cb) {
      handlers.set(name, cb);
    },
    off(name) {
      handlers.delete(name);
    },
    onreconnecting() {},
    onreconnected() {},
    onclose() {},
    start() {
      startCount += 1;
      state = HubConnectionState.Connecting;
      return new Promise((resolve, reject) => {
        resolveStart = () => {
          if (options.failStart) {
            state = HubConnectionState.Disconnected;
            reject(new Error("Backend unavailable"));
          } else {
            state = HubConnectionState.Connected;
            resolve();
          }
        };
      });
    },
    stop() {
      stopCount += 1;
      state = HubConnectionState.Disconnected;
      return Promise.resolve();
    },
    triggerStartComplete() {
      resolveStart?.();
    },
    counts() {
      return { startCount, stopCount };
    },
  };

  return conn;
}

test("shared manager prevents duplicate connections and StrictMode stop-during-negotiation", async () => {
  const fake = createFakeConnection();
  const manager = createControlTowerRealtimeManager(() => fake, {
    unmountGraceMs: 40,
    retryDelayMs: 500,
  });

  const states = [];
  const unsub1 = manager.subscribe(() => {}, (s) => states.push(s));
  // StrictMode immediate unmount + remount while negotiation is still in-flight
  unsub1();
  const unsub2 = manager.subscribe(() => {}, (s) => states.push(s));

  assert.equal(fake.counts().startCount, 1);
  assert.equal(fake.counts().stopCount, 0);

  fake.triggerStartComplete();
  await new Promise((r) => setTimeout(r, 10));

  assert.equal(manager.getState(), "Connected");
  assert.equal(fake.counts().stopCount, 0);

  unsub2();
  await new Promise((r) => setTimeout(r, 60));
  assert.equal(fake.counts().stopCount, 1);
});

test("shared manager waits for in-flight start to settle before stopping", async () => {
  const fake = createFakeConnection();
  const manager = createControlTowerRealtimeManager(() => fake, {
    unmountGraceMs: 10,
    retryDelayMs: 500,
  });

  const unsub = manager.subscribe(() => {}, () => {});
  unsub();

  // Wait past grace period while start() is still pending
  await new Promise((r) => setTimeout(r, 25));
  assert.equal(fake.counts().stopCount, 0);

  // Once negotiate/start settles, stop() runs cleanly
  fake.triggerStartComplete();
  await new Promise((r) => setTimeout(r, 10));
  assert.equal(fake.counts().stopCount, 1);
});

test("shared manager handles startup failure gracefully as Offline", async () => {
  const fake = createFakeConnection({ failStart: true });
  const manager = createControlTowerRealtimeManager(() => fake, {
    unmountGraceMs: 10,
    retryDelayMs: 500,
  });

  const unsub = manager.subscribe(() => {}, () => {});
  fake.triggerStartComplete();
  await new Promise((r) => setTimeout(r, 10));

  assert.equal(manager.getState(), "Offline");
  unsub();
});
