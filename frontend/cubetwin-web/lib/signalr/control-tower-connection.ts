import {
  HubConnectionBuilder,
  HubConnectionState,
  LogLevel,
  type HubConnection,
} from "@microsoft/signalr";

const API_BASE_URL =
  process.env.NEXT_PUBLIC_API_BASE_URL ?? "http://localhost:5113";

export const CONTROL_TOWER_HUB_URL = `${API_BASE_URL}/hubs/control-tower`;
export const CONTROL_TOWER_EVENT_NAME = "OperationalUpdate";

export type RealtimeConnectionState = "Connected" | "Reconnecting" | "Offline";

export type ControlTowerUpdateEvent = {
  eventType: string;
  entityType: string;
  entityId: string;
  message: string;
  occurredAtUtc: string;
};

export function createControlTowerConnection(): HubConnection {
  return new HubConnectionBuilder()
    .withUrl(CONTROL_TOWER_HUB_URL)
    .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
    .configureLogging(LogLevel.Warning)
    .build();
}

const UNMOUNT_GRACE_MS = 150;
const RETRY_DELAY_MS = 10000;

export function createControlTowerRealtimeManager(
  connectionFactory: () => HubConnection = createControlTowerConnection,
  options?: { unmountGraceMs?: number; retryDelayMs?: number }
) {
  const unmountGraceMs = options?.unmountGraceMs ?? UNMOUNT_GRACE_MS;
  const retryDelayMs = options?.retryDelayMs ?? RETRY_DELAY_MS;

  let connection: HubConnection | null = null;
  let connectionState: RealtimeConnectionState = "Offline";
  let startPromise: Promise<void> | null = null;
  let stopTimer: ReturnType<typeof setTimeout> | null = null;
  let retryTimer: ReturnType<typeof setTimeout> | null = null;

  const updateSubscribers = new Set<(event: ControlTowerUpdateEvent) => void>();
  const stateSubscribers = new Set<(state: RealtimeConnectionState) => void>();

  function setState(nextState: RealtimeConnectionState) {
    if (connectionState === nextState) return;
    connectionState = nextState;
    for (const listener of stateSubscribers) {
      listener(nextState);
    }
  }

  function clearTimers() {
    if (stopTimer !== null) {
      clearTimeout(stopTimer);
      stopTimer = null;
    }
    if (retryTimer !== null) {
      clearTimeout(retryTimer);
      retryTimer = null;
    }
  }

  function scheduleRetry() {
    if (retryTimer !== null || updateSubscribers.size === 0) return;
    retryTimer = setTimeout(() => {
      retryTimer = null;
      if (updateSubscribers.size > 0) {
        void ensureStarted();
      }
    }, retryDelayMs);
  }

  function ensureConnection(): HubConnection {
    if (connection) return connection;

    const conn = connectionFactory();
    conn.on(CONTROL_TOWER_EVENT_NAME, (event: ControlTowerUpdateEvent) => {
      for (const listener of updateSubscribers) {
        listener(event);
      }
    });
    conn.onreconnecting(() => {
      setState("Reconnecting");
    });
    conn.onreconnected(() => {
      setState("Connected");
    });
    conn.onclose(() => {
      setState("Offline");
      scheduleRetry();
    });

    connection = conn;
    return conn;
  }

  async function ensureStarted(): Promise<void> {
    if (updateSubscribers.size === 0) return;

    const conn = ensureConnection();
    if (conn.state === HubConnectionState.Connected) {
      setState("Connected");
      return;
    }
    if (startPromise) {
      return startPromise;
    }

    startPromise = conn
      .start()
      .then(() => {
        if (updateSubscribers.size > 0) {
          setState("Connected");
        }
      })
      .catch(() => {
        setState("Offline");
        scheduleRetry();
      })
      .finally(() => {
        startPromise = null;
      });

    return startPromise;
  }

  async function stopIfUnused(): Promise<void> {
    if (updateSubscribers.size > 0) return;

    // Wait for any in-flight negotiate/start to settle so SignalR never throws
    // "The connection was stopped during negotiation."
    if (startPromise) {
      await startPromise.catch(() => {});
    }

    if (updateSubscribers.size > 0 || !connection) return;

    if (connection.state !== HubConnectionState.Disconnected) {
      await connection.stop().catch(() => {});
    }
    setState("Offline");
  }

  function subscribe(
    onUpdate: (event: ControlTowerUpdateEvent) => void,
    onStateChange: (state: RealtimeConnectionState) => void
  ): () => void {
    clearTimers();
    updateSubscribers.add(onUpdate);
    stateSubscribers.add(onStateChange);
    onStateChange(connectionState);

    void ensureStarted();

    return () => {
      updateSubscribers.delete(onUpdate);
      stateSubscribers.delete(onStateChange);

      if (updateSubscribers.size === 0) {
        clearTimers();
        stopTimer = setTimeout(() => {
          stopTimer = null;
          void stopIfUnused();
        }, unmountGraceMs);
      }
    };
  }

  return {
    subscribe,
    getState: () => connectionState,
  };
}

const sharedManager = createControlTowerRealtimeManager();

export function subscribeControlTowerRealtime(
  onUpdate: (event: ControlTowerUpdateEvent) => void,
  onStateChange: (state: RealtimeConnectionState) => void
): () => void {
  return sharedManager.subscribe(onUpdate, onStateChange);
}
