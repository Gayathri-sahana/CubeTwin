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
  onReconnected?: () => void;
  enabled?: boolean;
  connectionFactory?: () => HubConnection;
};

export function useControlTowerRealtime({
  onUpdate,
  onReconnected,
  enabled = true,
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

  const onReconnectedRef = useRef(onReconnected);
  useEffect(() => {
    onReconnectedRef.current = onReconnected;
  }, [onReconnected]);

  const factoryRef = useRef(connectionFactory);
  useEffect(() => {
    factoryRef.current = connectionFactory;
  }, [connectionFactory]);

  useEffect(() => {
    if (!enabled) {
      return;
    }

    const handleEvent = (event: ControlTowerUpdateEvent) => {
      setLastEvent(event);
      onUpdateRef.current(event);
    };

    const handleReconnected = () => {
      onReconnectedRef.current?.();
    };

    if (!factoryRef.current) {
      return subscribeControlTowerRealtime(
        handleEvent,
        setConnectionState,
        handleReconnected,
      );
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
      if (!disposed) {
        setConnectionState("Connected");
        handleReconnected();
      }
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
  }, [enabled]);

  return {
    connectionState: enabled ? connectionState : ("Offline" as const),
    lastEvent,
  };
}
