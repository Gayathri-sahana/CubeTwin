import {
  DefaultHttpClient,
  HubConnectionBuilder,
  HubConnectionState,
  HttpError,
  LogLevel,
  NullLogger,
  type HubConnection,
  type HttpRequest,
  type HttpResponse,
  type IHttpConnectionOptions,
} from "@microsoft/signalr";

// Matches UNAUTHORIZED_EVENT in lib/api/csrf.ts without introducing a Node-ESM extension mismatch.
export const SIGNALR_UNAUTHORIZED_EVENT = "cubetwin:unauthorized";

function dispatchUnauthorizedEvent(): void {
  if (typeof window !== "undefined") {
    window.dispatchEvent(new CustomEvent(SIGNALR_UNAUTHORIZED_EVENT));
  }
}

export function shouldRunControlTowerPollingFallback(
  connectionState: RealtimeConnectionState,
): boolean {
  return connectionState !== "Connected";
}

export const CONTROL_TOWER_HUB_PATH = "/hubs/control-tower";
export const CONTROL_TOWER_EVENT_NAME = "OperationalUpdate";

export type HubUrlEnvironment = {
  nodeEnv?: string;
  signalrBaseUrl?: string;
  apiBaseUrl?: string;
};

/**
 * Resolves the SignalR Hub URL:
 * - Production default: relative same-origin `/hubs/control-tower` (requires a same-origin
 *   reverse proxy supporting WebSocket upgrades to ASP.NET Core so `__Host-cubetwin.auth` works).
 * - Development: uses explicitly configured `NEXT_PUBLIC_SIGNALR_BASE_URL` or
 *   `NEXT_PUBLIC_API_BASE_URL`, falling back to `http://localhost:5113`.
 */
export function resolveControlTowerHubUrl(env?: HubUrlEnvironment): string {
  const nodeEnv = env?.nodeEnv ?? process.env.NODE_ENV;
  const signalrBase = (
    env?.signalrBaseUrl ??
    process.env.NEXT_PUBLIC_SIGNALR_BASE_URL ??
    ""
  )
    .trim()
    .replace(/\/+$/, "");

  if (nodeEnv === "production") {
    return signalrBase
      ? `${signalrBase}${CONTROL_TOWER_HUB_PATH}`
      : CONTROL_TOWER_HUB_PATH;
  }

  const apiBase = (
    env?.apiBaseUrl ??
    process.env.NEXT_PUBLIC_API_BASE_URL ??
    ""
  )
    .trim()
    .replace(/\/+$/, "");
  const devBase = signalrBase || apiBase || "http://localhost:5113";
  return `${devBase}${CONTROL_TOWER_HUB_PATH}`;
}

export const CONTROL_TOWER_HUB_URL = resolveControlTowerHubUrl();

export type RealtimeConnectionState = "Connected" | "Reconnecting" | "Offline";

export type ControlTowerUpdateEvent = {
  eventType: string;
  entityType: string;
  entityId: string;
  message: string;
  occurredAtUtc: string;
};

/**
 * Extracts a structured HTTP status code from SignalR error objects (HttpError,
 * objects with numeric statusCode, or AggregateErrors.innerErrors).
 * Never relies on fragile error-message text matching.
 */
export function extractSignalRHttpStatusCode(error: unknown): number | null {
  if (!error || typeof error !== "object") return null;

  if (error instanceof HttpError && typeof error.statusCode === "number") {
    return error.statusCode;
  }

  const candidate = error as { statusCode?: unknown; innerErrors?: unknown };
  if (typeof candidate.statusCode === "number") {
    return candidate.statusCode;
  }

  if (Array.isArray(candidate.innerErrors)) {
    for (const inner of candidate.innerErrors) {
      const innerStatus = extractSignalRHttpStatusCode(inner);
      if (innerStatus === 401 || innerStatus === 403) {
        return innerStatus;
      }
    }
  }

  return null;
}

/**
 * Wraps SignalR's DefaultHttpClient to capture the exact HTTP 401/403 status code
 * from negotiate/transport responses even when SignalR wraps HttpError inside
 * FailedToNegotiateWithServerError.
 */
class StatusCapturingHttpClient extends DefaultHttpClient {
  lastAuthStatusCode: 401 | 403 | null = null;

  constructor() {
    super(NullLogger.instance);
  }

  override async send(request: HttpRequest): Promise<HttpResponse> {
    this.lastAuthStatusCode = null;
    try {
      const response = await super.send(request);
      if (response.statusCode === 401 || response.statusCode === 403) {
        this.lastAuthStatusCode = response.statusCode;
      }
      return response;
    } catch (error) {
      const status = extractSignalRHttpStatusCode(error);
      if (status === 401 || status === 403) {
        this.lastAuthStatusCode = status;
      }
      throw error;
    }
  }
}

const connectionHttpClients = new WeakMap<
  HubConnection,
  StatusCapturingHttpClient
>();

function resolveAuthFailureStatus(
  error: unknown,
  conn: HubConnection | null,
): 401 | 403 | null {
  const fromError = extractSignalRHttpStatusCode(error);
  if (fromError === 401 || fromError === 403) {
    return fromError;
  }
  if (conn) {
    const captured = connectionHttpClients.get(conn)?.lastAuthStatusCode ?? null;
    if (captured === 401 || captured === 403) {
      return captured;
    }
  }
  return null;
}

export function buildControlTowerConnectionOptions(
  httpClient?: StatusCapturingHttpClient,
): IHttpConnectionOptions {
  return {
    withCredentials: true,
    ...(httpClient ? { httpClient } : {}),
  };
}

export function createControlTowerConnection(
  hubUrl: string = resolveControlTowerHubUrl(),
): HubConnection {
  const httpClient = new StatusCapturingHttpClient();
  const connection = new HubConnectionBuilder()
    .withUrl(hubUrl, buildControlTowerConnectionOptions(httpClient))
    .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
    .configureLogging(LogLevel.Warning)
    .build();

  connectionHttpClients.set(connection, httpClient);
  return connection;
}

const UNMOUNT_GRACE_MS = 150;
const RETRY_DELAY_MS = 10000;

export type ControlTowerManagerOptions = {
  unmountGraceMs?: number;
  retryDelayMs?: number;
  onUnauthorized?: () => void;
};

export function createControlTowerRealtimeManager(
  connectionFactory: () => HubConnection = createControlTowerConnection,
  options?: ControlTowerManagerOptions,
) {
  const unmountGraceMs = options?.unmountGraceMs ?? UNMOUNT_GRACE_MS;
  const retryDelayMs = options?.retryDelayMs ?? RETRY_DELAY_MS;
  const onUnauthorized = options?.onUnauthorized ?? dispatchUnauthorizedEvent;

  let connection: HubConnection | null = null;
  let connectionState: RealtimeConnectionState = "Offline";
  let startPromise: Promise<void> | null = null;
  let stopTimer: ReturnType<typeof setTimeout> | null = null;
  let retryTimer: ReturnType<typeof setTimeout> | null = null;
  let authBlocked = false;
  let manuallyStopped = false;
  let lifecycleEpoch = 0;

  const updateSubscribers = new Set<(event: ControlTowerUpdateEvent) => void>();
  const stateSubscribers = new Set<(state: RealtimeConnectionState) => void>();
  const reconnectSubscribers = new Set<() => void>();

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
    if (
      retryTimer !== null ||
      updateSubscribers.size === 0 ||
      authBlocked ||
      manuallyStopped
    ) {
      return;
    }
    retryTimer = setTimeout(() => {
      retryTimer = null;
      if (updateSubscribers.size > 0 && !authBlocked && !manuallyStopped) {
        void ensureStarted();
      }
    }, retryDelayMs);
  }

  function handleAuthOrTransientFailure(
    error: unknown,
    conn: HubConnection,
    epoch: number,
  ) {
    if (epoch !== lifecycleEpoch) return;

    const authStatus = resolveAuthFailureStatus(error, conn);
    if (authStatus === 401) {
      authBlocked = true;
      clearTimers();
      setState("Offline");
      onUnauthorized();
      return;
    }
    if (authStatus === 403) {
      authBlocked = true;
      clearTimers();
      setState("Offline");
      return;
    }

    setState("Offline");
    scheduleRetry();
  }

  function ensureConnection(): HubConnection {
    if (connection) return connection;

    const epoch = lifecycleEpoch;
    const conn = connectionFactory();
    conn.on(CONTROL_TOWER_EVENT_NAME, (event: ControlTowerUpdateEvent) => {
      if (epoch !== lifecycleEpoch) return;
      for (const listener of updateSubscribers) {
        listener(event);
      }
    });
    conn.onreconnecting(() => {
      if (epoch !== lifecycleEpoch || manuallyStopped || authBlocked) return;
      setState("Reconnecting");
    });
    conn.onreconnected(() => {
      if (epoch !== lifecycleEpoch || manuallyStopped || authBlocked) return;
      setState("Connected");
      for (const listener of reconnectSubscribers) {
        listener();
      }
    });
    conn.onclose((error) => {
      if (epoch !== lifecycleEpoch) return;
      if (manuallyStopped || authBlocked || updateSubscribers.size === 0) {
        setState("Offline");
        return;
      }
      handleAuthOrTransientFailure(error, conn, epoch);
    });

    connection = conn;
    return conn;
  }

  async function ensureStarted(): Promise<void> {
    if (updateSubscribers.size === 0 || authBlocked || manuallyStopped) return;

    const epoch = lifecycleEpoch;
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
        if (
          epoch === lifecycleEpoch &&
          !manuallyStopped &&
          !authBlocked &&
          updateSubscribers.size > 0
        ) {
          setState("Connected");
        }
      })
      .catch((error) => {
        handleAuthOrTransientFailure(error, conn, epoch);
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

  /**
   * Immediately stops the active connection (after awaiting any in-flight negotiation),
   * cancels pending timers, and resets internal state so a future login can reconnect cleanly.
   */
  async function stop(): Promise<void> {
    lifecycleEpoch += 1;
    manuallyStopped = true;
    authBlocked = false;
    clearTimers();

    const pendingStart = startPromise;
    const currentConnection = connection;
    connection = null;

    if (pendingStart) {
      await pendingStart.catch(() => {});
    }

    if (
      currentConnection &&
      currentConnection.state !== HubConnectionState.Disconnected
    ) {
      await currentConnection.stop().catch(() => {});
    }

    setState("Offline");
  }

  function subscribe(
    onUpdate: (event: ControlTowerUpdateEvent) => void,
    onStateChange: (state: RealtimeConnectionState) => void,
    onReconnected?: () => void,
  ): () => void {
    clearTimers();
    manuallyStopped = false;
    authBlocked = false;

    updateSubscribers.add(onUpdate);
    stateSubscribers.add(onStateChange);
    if (onReconnected) {
      reconnectSubscribers.add(onReconnected);
    }
    onStateChange(connectionState);

    void ensureStarted();

    return () => {
      updateSubscribers.delete(onUpdate);
      stateSubscribers.delete(onStateChange);
      if (onReconnected) {
        reconnectSubscribers.delete(onReconnected);
      }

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
    stop,
    getState: () => connectionState,
  };
}

const sharedManager = createControlTowerRealtimeManager();

export function subscribeControlTowerRealtime(
  onUpdate: (event: ControlTowerUpdateEvent) => void,
  onStateChange: (state: RealtimeConnectionState) => void,
  onReconnected?: () => void,
): () => void {
  return sharedManager.subscribe(onUpdate, onStateChange, onReconnected);
}

export function stopControlTowerRealtime(): Promise<void> {
  return sharedManager.stop();
}
