"use client";

import { useEffect, useMemo, useRef, useState } from "react";
import { Canvas, useThree } from "@react-three/fiber";
import { Edges, OrbitControls } from "@react-three/drei";
import * as THREE from "three";
import type { OrbitControls as OrbitControlsImpl } from "three-stdlib";
import type { LoadPlanItem } from "@/lib/types/load-plan";
import { formatDimensionsM } from "@/lib/utils/units";

type CameraPreset = "iso" | "cargo" | "rear" | "front" | "side" | "top";

type TruckViewport3DProps = {
  truckLengthM: number;
  truckWidthM: number;
  truckHeightM: number;
  truckCode: string;
  placedParcels: LoadPlanItem[];
  selectedParcelId: string | null;
  onSelectParcel: (item: LoadPlanItem | null) => void;
};

const STANDARD_COLORS = [
  "#2563eb", // blue
  "#0d9488", // teal
  "#4f46e5", // indigo
  "#0284c7", // sky
  "#059669", // emerald
  "#7c3aed", // violet
];

function parcelColor(item: LoadPlanItem): string {
  if (item.fragile) return "#f59e0b";
  const seq = item.routeStopSequence ?? item.deliverySequence;
  return STANDARD_COLORS[Math.abs(seq) % STANDARD_COLORS.length];
}

function SpriteLabel({
  text,
  position,
  bgColor = "rgba(15, 23, 42, 0.9)",
  textColor = "#ffffff",
  scaleHeight = 0.24,
  renderOrder = 10,
}: {
  text: string;
  position: [number, number, number];
  bgColor?: string;
  textColor?: string;
  scaleHeight?: number;
  renderOrder?: number;
}) {
  const { texture, aspect } = useMemo(() => {
    const canvas = document.createElement("canvas");
    const ctx = canvas.getContext("2d");
    const fontSize = 36;
    const padX = 20;
    const padY = 12;
    const font = `600 ${fontSize}px ui-sans-serif, system-ui, -apple-system, sans-serif`;

    let textWidth = 120;
    if (ctx) {
      ctx.font = font;
      textWidth = Math.ceil(ctx.measureText(text).width);
    }

    canvas.width = Math.max(64, textWidth + padX * 2);
    canvas.height = fontSize + padY * 2;

    if (ctx) {
      ctx.font = font;
      const r = 14;
      ctx.fillStyle = bgColor;
      ctx.beginPath();
      ctx.roundRect(0, 0, canvas.width, canvas.height, r);
      ctx.fill();

      ctx.fillStyle = textColor;
      ctx.textAlign = "center";
      ctx.textBaseline = "middle";
      ctx.fillText(text, canvas.width / 2, canvas.height / 2 + 1);
    }

    const tex = new THREE.CanvasTexture(canvas);
    tex.colorSpace = THREE.SRGBColorSpace;
    tex.minFilter = THREE.LinearFilter;
    tex.needsUpdate = true;

    return {
      texture: tex,
      aspect: canvas.width / canvas.height,
    };
  }, [text, bgColor, textColor]);

  useEffect(() => {
    return () => {
      texture.dispose();
    };
  }, [texture]);

  return (
    <sprite
      position={position}
      scale={[scaleHeight * aspect, scaleHeight, 1]}
      renderOrder={renderOrder}
    >
      <spriteMaterial
        map={texture}
        transparent
        depthTest={false}
        depthWrite={false}
      />
    </sprite>
  );
}

/**
 * Computes a camera distance that fits a box of (projW, projH) + depthOffset
 * comfortably inside the perspective frustum for the current viewport aspect.
 */
function fitDistance(
  projW: number,
  projH: number,
  depthHalf: number,
  fovDeg: number,
  aspect: number,
  margin = 1.32,
): number {
  const vFovRad = THREE.MathUtils.degToRad(fovDeg);
  const tanHalfV = Math.tan(vFovRad / 2);
  const tanHalfH = tanHalfV * Math.max(aspect, 0.5);

  const distV = (projH * 0.5 * margin) / tanHalfV;
  const distH = (projW * 0.5 * margin) / tanHalfH;
  return Math.max(distV, distH) + depthHalf;
}

function CameraController({
  preset,
  bayL,
  bayH,
  bayW,
  cargoCenter,
  cargoSize,
  controlsRef,
}: {
  preset: { view: CameraPreset; nonce: number };
  bayL: number;
  bayH: number;
  bayW: number;
  cargoCenter: [number, number, number];
  cargoSize: [number, number, number];
  controlsRef: React.RefObject<OrbitControlsImpl | null>;
}) {
  const { camera, size } = useThree();

  useEffect(() => {
    const persp = camera as THREE.PerspectiveCamera;
    const fov = persp.fov ?? 45;
    const aspect = size.width > 0 && size.height > 0 ? size.width / size.height : 1.6;
    const midY = bayH / 2;

    // Include label headroom above the cargo bay so door/cab labels never clip.
    const labeledH = bayH + 0.7;

    if (preset.view === "cargo") {
      const [cL, cH, cW] = cargoSize;
      const radius = Math.max(0.55, Math.hypot(cL, cH, cW) * 0.55);
      const dist = fitDistance(radius * 2, radius * 2, radius * 0.35, fov, aspect, 1.45);
      const dir = new THREE.Vector3(0.75, 0.55, 0.85).normalize();
      camera.position.set(
        cargoCenter[0] + dir.x * dist,
        cargoCenter[1] + dir.y * dist,
        cargoCenter[2] + dir.z * dist,
      );
      if (controlsRef.current) {
        controlsRef.current.target.set(...cargoCenter);
        controlsRef.current.update();
      } else {
        camera.lookAt(...cargoCenter);
      }
      return;
    }

    let target: [number, number, number] = [0, midY, 0];

    if (preset.view === "front") {
      const dist = fitDistance(bayW, labeledH, bayL / 2, fov, aspect, 1.35);
      camera.position.set(-dist, midY + bayH * 0.12, 0);
    } else if (preset.view === "rear") {
      const dist = fitDistance(bayW, labeledH, bayL / 2, fov, aspect, 1.35);
      camera.position.set(dist, midY + bayH * 0.12, 0);
    } else if (preset.view === "side") {
      const dist = fitDistance(bayL + 0.8, labeledH, bayW / 2, fov, aspect, 1.28);
      camera.position.set(0, midY + bayH * 0.08, dist);
    } else if (preset.view === "top") {
      const dist = fitDistance(bayL + 0.8, bayW + 0.6, bayH / 2, fov, aspect, 1.28);
      camera.position.set(0, midY + dist, 0.01);
    } else {
      // Full Truck (3D Iso): fit the entire cargo bay + labels cleanly inside viewport
      const projW = bayL * 0.78 + bayW * 0.65 + 0.8;
      const projH = labeledH + bayW * 0.25;
      const depthHalf = (bayL + bayW) * 0.32;
      const dist = fitDistance(projW, projH, depthHalf, fov, aspect, 1.28);
      const dir = new THREE.Vector3(0.72, 0.42, 0.78).normalize();
      target = [0, midY + 0.08, 0];
      camera.position.set(
        target[0] + dir.x * dist,
        target[1] + dir.y * dist,
        target[2] + dir.z * dist,
      );
    }

    if (controlsRef.current) {
      controlsRef.current.target.set(...target);
      controlsRef.current.update();
    } else {
      camera.lookAt(...target);
    }
  }, [preset, bayL, bayH, bayW, cargoCenter, cargoSize, camera, size.width, size.height, controlsRef]);

  return null;
}

export default function TruckViewport3D({
  truckLengthM,
  truckWidthM,
  truckHeightM,
  truckCode,
  placedParcels,
  selectedParcelId,
  onSelectParcel,
}: TruckViewport3DProps) {
  const controlsRef = useRef<OrbitControlsImpl | null>(null);
  const [preset, setPreset] = useState<{ view: CameraPreset; nonce: number }>({
    view: "iso",
    nonce: 0,
  });
  const [showLabels, setShowLabels] = useState(true);
  const [maxStep, setMaxStep] = useState<number>(placedParcels.length);

  const effectiveMaxStep = Math.min(maxStep, placedParcels.length);
  const visibleParcels = placedParcels.filter(
    (p) => p.loadingSequence <= effectiveMaxStep,
  );

  const bayL = Math.max(0.5, truckLengthM);
  const bayW = Math.max(0.5, truckWidthM);
  const bayH = Math.max(0.5, truckHeightM);

  const cargoBounds = visibleParcels.reduce(
    (acc, p) => {
      const minX = p.positionXM - bayL / 2;
      const maxX = p.positionXM + p.orientedLengthM - bayL / 2;
      const minY = p.positionYM;
      const maxY = p.positionYM + p.orientedHeightM;
      const minZ = p.positionZM - bayW / 2;
      const maxZ = p.positionZM + p.orientedWidthM - bayW / 2;
      return {
        minX: Math.min(acc.minX, minX),
        maxX: Math.max(acc.maxX, maxX),
        minY: Math.min(acc.minY, minY),
        maxY: Math.max(acc.maxY, maxY),
        minZ: Math.min(acc.minZ, minZ),
        maxZ: Math.max(acc.maxZ, maxZ),
      };
    },
    {
      minX: Infinity,
      maxX: -Infinity,
      minY: Infinity,
      maxY: -Infinity,
      minZ: Infinity,
      maxZ: -Infinity,
    },
  );

  const cargoCenter: [number, number, number] =
    visibleParcels.length > 0
      ? [
          (cargoBounds.minX + cargoBounds.maxX) / 2,
          (cargoBounds.minY + cargoBounds.maxY) / 2,
          (cargoBounds.minZ + cargoBounds.maxZ) / 2,
        ]
      : [0, bayH / 2, 0];

  const cargoSize: [number, number, number] =
    visibleParcels.length > 0
      ? [
          Math.max(0.4, cargoBounds.maxX - cargoBounds.minX),
          Math.max(0.4, cargoBounds.maxY - cargoBounds.minY),
          Math.max(0.4, cargoBounds.maxZ - cargoBounds.minZ),
        ]
      : [bayL, bayH, bayW];

  function selectView(view: CameraPreset) {
    setPreset((prev) => ({ view, nonce: prev.nonce + 1 }));
  }

  return (
    <div className="rounded-xl border border-slate-200 bg-white p-4 shadow-sm">
      <div className="mb-3 flex flex-wrap items-center justify-between gap-3">
        <div>
          <h2 className="text-base font-semibold text-slate-900">
            3D Cargo Bay — {truckCode}
          </h2>
          <p className="text-xs text-slate-500">
            Internal bay: {formatDimensionsM(truckLengthM, truckWidthM, truckHeightM)} · Drag to orbit, scroll to zoom, right-drag to pan
          </p>
        </div>

        <div className="flex flex-wrap items-center gap-1.5">
          {(["iso", "cargo", "rear", "front", "side", "top"] as CameraPreset[]).map(
            (v) => (
              <button
                key={v}
                type="button"
                onClick={() => selectView(v)}
                className={`rounded-md px-2.5 py-1 text-xs font-medium capitalize ${
                  preset.view === v
                    ? "bg-blue-600 text-white"
                    : "border border-slate-200 bg-white text-slate-700 hover:bg-slate-50"
                }`}
              >
                {v === "iso"
                  ? "Full Truck"
                  : v === "cargo"
                    ? "Focus Cargo"
                    : v === "rear"
                      ? "Rear Door"
                      : v === "front"
                        ? "Cab Front"
                        : v}
              </button>
            ),
          )}
          <button
            type="button"
            onClick={() => setShowLabels((s) => !s)}
            className={`ml-1 rounded-md border px-2.5 py-1 text-xs font-medium ${
              showLabels
                ? "border-slate-300 bg-slate-100 text-slate-800"
                : "border-slate-200 bg-white text-slate-500"
            }`}
          >
            Labels: {showLabels ? "On" : "Off"}
          </button>
        </div>
      </div>

      <div className="relative h-[460px] w-full overflow-hidden rounded-lg border border-slate-200 bg-slate-950">
        <Canvas
          shadows
          camera={{ fov: 45, near: 0.05, far: 250 }}
          onPointerMissed={() => onSelectParcel(null)}
        >
          <color attach="background" args={["#0f172a"]} />
          <ambientLight intensity={0.75} />
          <directionalLight position={[10, 15, 10]} intensity={1.1} />
          <directionalLight position={[-10, 8, -10]} intensity={0.4} />

          <CameraController
            preset={preset}
            bayL={bayL}
            bayH={bayH}
            bayW={bayW}
            cargoCenter={cargoCenter}
            cargoSize={cargoSize}
            controlsRef={controlsRef}
          />
          <OrbitControls
            ref={controlsRef}
            makeDefault
            enableDamping
            dampingFactor={0.08}
            minDistance={0.6}
            maxDistance={Math.max(bayL, bayW, bayH) * 5}
          />

          {/* Floor plane & reference grid */}
          <gridHelper
            args={[Math.max(bayL, bayW) * 2.2, 20, "#334155", "#1e293b"]}
            position={[0, -0.002, 0]}
          />
          <mesh position={[0, -0.015, 0]} receiveShadow>
            <boxGeometry args={[bayL, 0.03, bayW]} />
            <meshStandardMaterial color="#1e293b" />
          </mesh>

          {/* Cargo bay wireframe bounds */}
          <mesh position={[0, bayH / 2, 0]}>
            <boxGeometry args={[bayL, bayH, bayW]} />
            <meshBasicMaterial transparent opacity={0.04} color="#94a3b8" depthWrite={false} />
            <Edges color="#64748b" />
          </mesh>

          {/* Cab / Front bulkhead (X = 0 -> -bayL / 2) */}
          <mesh position={[-bayL / 2 - 0.02, bayH / 2, 0]}>
            <boxGeometry args={[0.04, bayH, bayW]} />
            <meshStandardMaterial color="#334155" transparent opacity={0.7} />
          </mesh>
          <SpriteLabel
            text="Cab Front (X=0)"
            position={[-bayL / 2, bayH + 0.3, 0]}
            bgColor="rgba(30, 41, 59, 0.92)"
            scaleHeight={0.28}
          />

          {/* Rear Loading Door frame (X = L -> +bayL / 2) */}
          <mesh position={[bayL / 2, 0.015, 0]}>
            <boxGeometry args={[0.06, 0.03, bayW]} />
            <meshStandardMaterial color="#10b981" />
          </mesh>
          <mesh position={[bayL / 2, bayH / 2, -bayW / 2]}>
            <boxGeometry args={[0.05, bayH, 0.05]} />
            <meshStandardMaterial color="#10b981" />
          </mesh>
          <mesh position={[bayL / 2, bayH / 2, bayW / 2]}>
            <boxGeometry args={[0.05, bayH, 0.05]} />
            <meshStandardMaterial color="#10b981" />
          </mesh>
          <mesh position={[bayL / 2, bayH, 0]}>
            <boxGeometry args={[0.05, 0.05, bayW]} />
            <meshStandardMaterial color="#10b981" />
          </mesh>
          <SpriteLabel
            text="Rear Loading Door"
            position={[bayL / 2, bayH + 0.3, 0]}
            bgColor="rgba(4, 120, 87, 0.94)"
            scaleHeight={0.28}
          />

          {/* Placed Parcels (exact 1:1 metres from API) */}
          {visibleParcels.map((item, idx) => {
            const len = item.orientedLengthM;
            const hgt = item.orientedHeightM;
            const wid = item.orientedWidthM;
            const cx = item.positionXM + item.orientedLengthM / 2 - bayL / 2;
            const cy = item.positionYM + item.orientedHeightM / 2;
            const cz = item.positionZM + item.orientedWidthM / 2 - bayW / 2;

            const isSelected = selectedParcelId === item.parcelId;
            const baseColor = parcelColor(item);
            // Stagger label height slightly to prevent overlapping labels on adjacent parcels
            const labelY = cy + hgt / 2 + 0.14 + (idx % 3) * 0.11;

            return (
              <group key={item.parcelId}>
                <mesh
                  position={[cx, cy, cz]}
                  onClick={(e) => {
                    e.stopPropagation();
                    onSelectParcel(item);
                  }}
                >
                  <boxGeometry args={[len, hgt, wid]} />
                  <meshStandardMaterial
                    color={baseColor}
                    emissive={isSelected ? "#ffffff" : "#000000"}
                    emissiveIntensity={isSelected ? 0.35 : 0}
                    transparent
                    opacity={0.92}
                  />
                  <Edges
                    color={isSelected ? "#facc15" : "#0f172a"}
                    lineWidth={isSelected ? 2 : 1}
                  />
                </mesh>
                {showLabels && (
                  <SpriteLabel
                    text={
                      isSelected
                        ? `#${item.loadingSequence} · S${item.routeStopSequence ?? item.deliverySequence} · ${item.trackingNumber}`
                        : `#${item.loadingSequence} · S${item.routeStopSequence ?? item.deliverySequence}`
                    }
                    position={[cx, labelY, cz]}
                    bgColor={
                      isSelected
                        ? "rgba(250, 204, 21, 0.96)"
                        : "rgba(15, 23, 42, 0.9)"
                    }
                    textColor={isSelected ? "#0f172a" : "#ffffff"}
                    scaleHeight={isSelected ? 0.22 : 0.16}
                    renderOrder={isSelected ? 25 : 15}
                  />
                )}
              </group>
            );
          })}
        </Canvas>
      </div>

      {placedParcels.length > 0 && (
        <div className="mt-3 flex flex-wrap items-center justify-between gap-4 border-t border-slate-100 pt-3">
          <div className="flex items-center gap-3 text-xs text-slate-600">
            <span className="inline-flex items-center gap-1.5">
              <span className="h-3 w-3 rounded-sm bg-blue-600" /> Standard Parcel
            </span>
            <span className="inline-flex items-center gap-1.5">
              <span className="h-3 w-3 rounded-sm bg-amber-500" /> Fragile (No Top Stack)
            </span>
            <span className="inline-flex items-center gap-1.5">
              <span className="h-3 w-3 rounded-sm bg-emerald-500" /> Rear Door
            </span>
          </div>

          <div className="flex items-center gap-3">
            <label className="text-xs font-medium text-slate-700">
              Loading Step: {effectiveMaxStep} / {placedParcels.length}
            </label>
            <input
              type="range"
              min={1}
              max={placedParcels.length}
              value={effectiveMaxStep}
              onChange={(e) => setMaxStep(Number(e.target.value))}
              className="w-36 accent-blue-600"
              aria-label="Loading sequence step"
            />
          </div>
        </div>
      )}
    </div>
  );
}
