import test from "node:test";
import assert from "node:assert/strict";
import { HttpError, HubConnectionState } from "@microsoft/signalr";
import {
  buildControlTowerConnectionOptions,
  CONTROL_TOWER_EVENT_NAME,
  CONTROL_TOWER_HUB_PATH,
  CONTROL_TOWER_HUB_URL,
  createControlTowerConnection,
  createControlTowerRealtimeManager,
  extractSignalRHttpStatusCode,
  resolveControlTowerHubUrl,
  shouldRunControlTowerPollingFallback,
  SIGNALR_UNAUTHORIZED_EVENT,
} from "./control-tower-connection.ts";
import { canConnectControlTowerRealtime } from "../utils/auth-helpers.ts";

test("control tower hub URL and event name match backend contract", () => {
  assert.equal(CONTROL_TOWER_HUB_PATH, "/hubs/control-tower");
  assert.ok(CONTROL_TOWER_HUB_URL.endsWith("/hubs/control-tower"));
  assert.equal(CONTROL_TOWER_EVENT_NAME, "OperationalUpdate");
  assert.equal(SIGNALR_UNAUTHORIZED_EVENT, "cubetwin:unauthorized");
});

test("resolveControlTowerHubUrl defaults to relative same-origin path in production and supports dev overrides", () => {
  // Production default: relative same-origin path (even if NEXT_PUBLIC_API_BASE_URL is set)
  assert.equal(
    resolveControlTowerHubUrl({
      nodeEnv: "production",
      apiBaseUrl: "http://localhost:5113",
      signalrBaseUrl: "",
    }),
    "/hubs/control-tower",
  );

  // Production explicit NEXT_PUBLIC_SIGNALR_BASE_URL override
  assert.equal(
    resolveControlTowerHubUrl({
      nodeEnv: "production",
      signalrBaseUrl: "https://hubs.cubetwin.example/",
    }),
    "https://hubs.cubetwin.example/hubs/control-tower",
  );

  // Development: prefers NEXT_PUBLIC_SIGNALR_BASE_URL, falls back to NEXT_PUBLIC_API_BASE_URL, then localhost:5113
  assert.equal(
    resolveControlTowerHubUrl({
      nodeEnv: "development",
      signalrBaseUrl: "http://localhost:5200/",
      apiBaseUrl: "http://localhost:5113",
    }),
    "http://localhost:5200/hubs/control-tower",
  );
  assert.equal(
    resolveControlTowerHubUrl({
      nodeEnv: "development",
      signalrBaseUrl: "",
      apiBaseUrl: "http://localhost:5114/",
    }),
    "http://localhost:5114/hubs/control-tower",
  );
  assert.equal(
    resolveControlTowerHubUrl({
      nodeEnv: "development",
      signalrBaseUrl: "",
      apiBaseUrl: "",
    }),
    "http://localhost:5113/hubs/control-tower",
  );
});

test("connection options explicitly enable cookie credentials without query-string tokens", () => {
  const opts = buildControlTowerConnectionOptions();
  assert.equal(opts.withCredentials, true);
  assert.equal(opts.accessTokenFactory, undefined);

  const conn = createControlTowerConnection("http://localhost:5113/hubs/control-tower");
  assert.equal(typeof conn.start, "function");
  assert.equal(typeof conn.stop, "function");
  assert.equal(typeof conn.on, "function");
  assert.equal(typeof conn.off, "function");
});

test("extractSignalRHttpStatusCode inspects structured HttpError and innerErrors without text matching", () => {
  assert.equal(extractSignalRHttpStatusCode(new HttpError("Unauthorized", 401)), 401);
  assert.equal(extractSignalRHttpStatusCode(new HttpError("Forbidden", 403)), 403);
  assert.equal(
    extractSignalRHttpStatusCode({
      innerErrors: [new Error("ws failed"), new HttpError("Unauthorized", 401)],
    }),
    401,
  );
  // Plain error text mentioning 401/403 must NOT be misclassified
  assert.equal(extractSignalRHttpStatusCode(new Error("Server returned 401 in message")), null);
  assert.equal(extractSignalRHttpStatusCode(new TypeError("Failed to fetch")), null);
});

function createFakeConnection(options = {}) {
  let state = HubConnectionState.Disconnected;
  let startCount = 0;
  let stopCount = 0;
  let resolveStart = null;
  let reconnectingCb = null;
  let reconnectedCb = null;
  let closeCb = null;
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
    onreconnecting(cb) {
      reconnectingCb = cb;
    },
    onreconnected(cb) {
      reconnectedCb = cb;
    },
    onclose(cb) {
      closeCb = cb;
    },
    start() {
      startCount += 1;
      state = HubConnectionState.Connecting;
      if (options.autoSettle) {
        return new Promise((resolve, reject) => {
          setTimeout(() => {
            if (options.failError) {
              state = HubConnectionState.Disconnected;
              reject(options.failError);
            } else if (options.failStart) {
              state = HubConnectionState.Disconnected;
              reject(new Error("Backend unavailable"));
            } else {
              state = HubConnectionState.Connected;
              resolve();
            }
          }, 0);
        });
      }
      return new Promise((resolve, reject) => {
        resolveStart = () => {
          if (options.failError) {
            state = HubConnectionState.Disconnected;
            reject(options.failError);
          } else if (options.failStart) {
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
    triggerReconnecting() {
      state = HubConnectionState.Reconnecting;
      reconnectingCb?.(new Error("transient drop"));
    },
    triggerReconnected() {
      state = HubConnectionState.Connected;
      reconnectedCb?.("conn-id-2");
    },
    triggerClose(error) {
      state = HubConnectionState.Disconnected;
      closeCb?.(error);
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

  await new Promise((r) => setTimeout(r, 25));
  assert.equal(fake.counts().stopCount, 0);

  fake.triggerStartComplete();
  await new Promise((r) => setTimeout(r, 10));
  assert.equal(fake.counts().stopCount, 1);
});

test("401 startup failure stops retries and dispatches UNAUTHORIZED_EVENT", async () => {
  let unauthorizedCount = 0;
  const fake = createFakeConnection({
    failError: new HttpError("Unauthorized", 401),
  });
  const manager = createControlTowerRealtimeManager(() => fake, {
    unmountGraceMs: 10,
    retryDelayMs: 25,
    onUnauthorized: () => {
      unauthorizedCount += 1;
    },
  });

  const unsub = manager.subscribe(() => {}, () => {});
  fake.triggerStartComplete();
  await new Promise((r) => setTimeout(r, 70));

  assert.equal(manager.getState(), "Offline");
  assert.equal(unauthorizedCount, 1);
  // Must NOT retry after 401
  assert.equal(fake.counts().startCount, 1);
  unsub();
});

test("403 startup failure stops retries without dispatching UNAUTHORIZED_EVENT", async () => {
  let unauthorizedCount = 0;
  const fake = createFakeConnection({
    failError: new HttpError("Forbidden", 403),
  });
  const manager = createControlTowerRealtimeManager(() => fake, {
    unmountGraceMs: 10,
    retryDelayMs: 25,
    onUnauthorized: () => {
      unauthorizedCount += 1;
    },
  });

  const unsub = manager.subscribe(() => {}, () => {});
  fake.triggerStartComplete();
  await new Promise((r) => setTimeout(r, 70));

  assert.equal(manager.getState(), "Offline");
  assert.equal(unauthorizedCount, 0);
  // Must NOT retry after 403
  assert.equal(fake.counts().startCount, 1);
  unsub();
});

test("transient backend/network errors stay Offline and retry with backoff", async () => {
  let unauthorizedCount = 0;
  const fake = createFakeConnection({ failStart: true, autoSettle: true });
  const manager = createControlTowerRealtimeManager(() => fake, {
    unmountGraceMs: 10,
    retryDelayMs: 25,
    onUnauthorized: () => {
      unauthorizedCount += 1;
    },
  });

  const unsub = manager.subscribe(() => {}, () => {});
  await new Promise((r) => setTimeout(r, 75));

  assert.equal(manager.getState(), "Offline");
  assert.equal(unauthorizedCount, 0);
  assert.ok(fake.counts().startCount >= 2, "Expected transient failure to retry");

  await manager.stop();
  unsub();
});

test("stop() stops active connection, handles in-flight negotiation safely, cancels retry timers, and allows reconnect after login", async () => {
  const created = [];
  const manager = createControlTowerRealtimeManager(
    () => {
      const fake = createFakeConnection();
      created.push(fake);
      return fake;
    },
    { unmountGraceMs: 10, retryDelayMs: 30 },
  );

  // 1. Stop during active connection
  const unsub1 = manager.subscribe(() => {}, () => {});
  created[0].triggerStartComplete();
  await new Promise((r) => setTimeout(r, 10));
  assert.equal(manager.getState(), "Connected");

  await manager.stop();
  assert.equal(created[0].counts().stopCount, 1);
  assert.equal(manager.getState(), "Offline");
  unsub1();

  // 2. Stop during in-flight negotiation
  const unsub2 = manager.subscribe(() => {}, () => {});
  const stopPromise = manager.stop();
  assert.equal(created[1].counts().stopCount, 0);
  created[1].triggerStartComplete();
  await stopPromise;
  assert.equal(created[1].counts().stopCount, 1);
  assert.equal(manager.getState(), "Offline");
  unsub2();

  // 3. New authenticated session after logout starts a fresh connection cleanly
  const unsub3 = manager.subscribe(() => {}, () => {});
  created[2].triggerStartComplete();
  await new Promise((r) => setTimeout(r, 10));
  assert.equal(manager.getState(), "Connected");
  assert.equal(created.length, 3);
  await manager.stop();
  unsub3();
});

test("stop() cancels pending retry timers so logged-out sessions do not reconnect", async () => {
  const fake = createFakeConnection({ failStart: true });
  const manager = createControlTowerRealtimeManager(() => fake, {
    unmountGraceMs: 10,
    retryDelayMs: 30,
  });

  const unsub = manager.subscribe(() => {}, () => {});
  fake.triggerStartComplete();
  await new Promise((r) => setTimeout(r, 10));
  assert.equal(fake.counts().startCount, 1);

  // Logout before retry timer fires
  await manager.stop();
  unsub();

  await new Promise((r) => setTimeout(r, 60));
  assert.equal(fake.counts().startCount, 1);
});

test("reconnection triggers exactly one catch-up callback and toggles 45s REST polling fallback", async () => {
  const fake = createFakeConnection();
  const manager = createControlTowerRealtimeManager(() => fake, {
    unmountGraceMs: 10,
    retryDelayMs: 500,
  });

  const states = [];
  let catchUpCalls = 0;

  const unsub = manager.subscribe(
    () => {},
    (s) => states.push(s),
    () => {
      catchUpCalls += 1;
    },
  );

  // Initially Offline -> REST fallback polling active
  assert.equal(shouldRunControlTowerPollingFallback(manager.getState()), true);

  fake.triggerStartComplete();
  await new Promise((r) => setTimeout(r, 10));
  assert.equal(manager.getState(), "Connected");
  assert.equal(shouldRunControlTowerPollingFallback(manager.getState()), false);
  assert.equal(catchUpCalls, 0);

  // Drop to Reconnecting -> REST fallback polling resumes
  fake.triggerReconnecting();
  assert.equal(manager.getState(), "Reconnecting");
  assert.equal(shouldRunControlTowerPollingFallback(manager.getState()), true);

  // Reconnect -> stops REST fallback polling and triggers exactly one catch-up callback
  fake.triggerReconnected();
  assert.equal(manager.getState(), "Connected");
  assert.equal(shouldRunControlTowerPollingFallback(manager.getState()), false);
  assert.equal(catchUpCalls, 1);

  await manager.stop();
  unsub();
});

test("role gating allows Admin, Supervisor, and Operator but blocks Driver, loading, and unauthenticated users", () => {
  const base = {
    id: "u1",
    email: "user@example.test",
    role: "Administrator",
    operationsDesignation: null,
    driverId: null,
    mustSetPassword: false,
    lastLoginAt: null,
    effectiveAlertRole: "SystemAdministrator",
  };

  assert.equal(canConnectControlTowerRealtime("authenticated", base), true);
  assert.equal(
    canConnectControlTowerRealtime("authenticated", {
      ...base,
      role: "OperationsStaff",
      operationsDesignation: "Supervisor",
    }),
    true,
  );
  assert.equal(
    canConnectControlTowerRealtime("authenticated", {
      ...base,
      role: "OperationsStaff",
      operationsDesignation: "Operator",
    }),
    true,
  );
  assert.equal(
    canConnectControlTowerRealtime("authenticated", {
      ...base,
      role: "Driver",
      driverId: "drv-1",
    }),
    false,
  );
  assert.equal(canConnectControlTowerRealtime("loading", base), false);
  assert.equal(canConnectControlTowerRealtime("unauthenticated", null), false);
});
