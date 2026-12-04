import test from "node:test";
import assert from "node:assert/strict";
import {
  CONTROL_TOWER_EVENT_NAME,
  CONTROL_TOWER_HUB_URL,
  createControlTowerConnection,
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
