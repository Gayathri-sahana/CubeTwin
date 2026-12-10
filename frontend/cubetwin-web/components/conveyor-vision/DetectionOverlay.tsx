"use client";

import type { DetectionResult } from "@/lib/types/conveyor-vision";

type DetectionOverlayProps = {
  imageUrl: string;
  alt: string;
  detectionResult: DetectionResult | null;
};

export default function DetectionOverlay({
  imageUrl,
  alt,
  detectionResult,
}: DetectionOverlayProps) {
  const detections = detectionResult?.detections ?? [];
  const imgW = detectionResult?.imageWidthPx ?? 0;
  const imgH = detectionResult?.imageHeightPx ?? 0;

  return (
    <div className="relative overflow-hidden rounded-xl border border-slate-200 bg-slate-950">
      {/* eslint-disable-next-line @next/next/no-img-element */}
      <img
        src={imageUrl}
        alt={alt}
        className="block max-h-[420px] w-full object-contain"
      />
      {detections.length > 0 && imgW > 0 && imgH > 0 && (
        <svg
          viewBox={`0 0 ${imgW} ${imgH}`}
          preserveAspectRatio="xMidYMid meet"
          className="pointer-events-none absolute inset-0 h-full w-full"
        >
          {detections.map((box, idx) => {
            const color = box.isReferenceObject ? "#f59e0b" : "#10b981";
            return (
              <g key={`${box.label}-${idx}`}>
                <rect
                  x={box.x}
                  y={box.y}
                  width={box.width}
                  height={box.height}
                  fill="none"
                  stroke={color}
                  strokeWidth={Math.max(2, imgW * 0.004)}
                />
                <text
                  x={box.x + 6}
                  y={Math.max(18, box.y - 6)}
                  fill={color}
                  fontSize={Math.max(14, imgW * 0.022)}
                  fontWeight="600"
                >
                  {box.label} ({Math.round(box.confidence * 100)}%)
                </text>
              </g>
            );
          })}
        </svg>
      )}
    </div>
  );
}
