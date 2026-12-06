"use client";

import { useEffect, useRef, useState } from "react";
import type { HubConnection } from "@microsoft/signalr";
import {
  CONTROL_TOWER_EVENT_NAME,
  subscribeControlTowerRealtime,
  type ControlTowerUpdateEvent,
  type RealtimeConnectionState,
} from "./control-tower-connection";

export type UseControlTowerRealtimeOptions = {
  onUpdate: (event: ControlTowerUpdateEvent) => void;
  connectionFactory?: () => HubConnection;
};

export function useControlTowerRealtime({
  onUpdate,
  connectionFactory,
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
    const handleEvent = (event: ControlTowerUpdateEvent) => {
      setLastEvent(event);
      onUpdateRef.current(event);
    };

    if (!factoryRef.current) {
      return subscribeControlTowerRealtime(handleEvent, setConnectionState);
    }

    let disposed = false;
    const connection = factoryRef.current();

    const handleUpdate = (event: ControlTowerUpdateEvent) => {
      if (disposed) return;
      handleEvent(event);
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

    const startPromise = connection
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
      void startPromise.finally(() => {
        void connection.stop().catch(() => {});
      });
    };
  }, []);

  return { connectionState, lastEvent };
}
