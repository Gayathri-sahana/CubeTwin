import {
  HubConnectionBuilder,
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
