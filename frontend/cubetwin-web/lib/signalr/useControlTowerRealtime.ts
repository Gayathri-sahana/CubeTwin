"use client";

import { useEffect, useRef, useState } from "react";
import type { HubConnection } from "@microsoft/signalr";
import {
  CONTROL_TOWER_EVENT_NAME,
  createControlTowerConnection,
  type ControlTowerUpdateEvent,
  type RealtimeConnectionState,
} from "./control-tower-connection";

export type UseControlTowerRealtimeOptions = {
  onUpdate: (event: ControlTowerUpdateEvent) => void;
  connectionFactory?: () => HubConnection;
};

export function useControlTowerRealtime({
  onUpdate,
  connectionFactory = createControlTowerConnection,
}: UseControlTowerRealtimeOptions) {
  const [connectionState, setConnectionState] =
    useState<RealtimeConnectionState>("Offline");
  const [lastEvent, setLastEvent] = useState<ControlTowerUpdateEvent | null>(
    null,
  );

  const onUpdateRef = useRef(onUpdate);
  useEffect(() => {
    onUpdateRef.current = onUpdate;
  }, [onUpdate]);

  const factoryRef = useRef(connectionFactory);
  useEffect(() => {
    factoryRef.current = connectionFactory;
  }, [connectionFactory]);

  useEffect(() => {
    let disposed = false;
    const connection = factoryRef.current();

    const handleUpdate = (event: ControlTowerUpdateEvent) => {
      if (disposed) return;
      setLastEvent(event);
      onUpdateRef.current(event);
    };

    connection.on(CONTROL_TOWER_EVENT_NAME, handleUpdate);
    connection.onreconnecting(() => {
      if (!disposed) setConnectionState("Reconnecting");
    });
    connection.onreconnected(() => {
      if (!disposed) setConnectionState("Connected");
    });
    connection.onclose(() => {
      if (!disposed) setConnectionState("Offline");
    });

    connection
      .start()
      .then(() => {
        if (!disposed) setConnectionState("Connected");
      })
      .catch(() => {
        if (!disposed) setConnectionState("Offline");
      });

    return () => {
      disposed = true;
      connection.off(CONTROL_TOWER_EVENT_NAME, handleUpdate);
      void connection.stop().catch(() => {});
    };
  }, []);

  return { connectionState, lastEvent };
}
