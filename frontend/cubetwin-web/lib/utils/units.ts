const ROUND_PRECISION = 1e6;

function cleanFloat(value: number): number {
  return Math.round(value * ROUND_PRECISION) / ROUND_PRECISION;
}

export function metresToMm(metres: number): number {
  return cleanFloat(metres * 1000);
}

export function mmToMetres(millimetres: number): number {
  return cleanFloat(millimetres / 1000);
}

export function formatMetres(value: number, maxDecimals = 4): string {
  return `${Number(value.toFixed(maxDecimals))} m`;
}

export function formatDimensionsM(lengthM: number, widthM: number, heightM: number, maxDecimals = 4): string {
  const fmt = (n: number) => Number(n.toFixed(maxDecimals));
  return `${fmt(lengthM)} × ${fmt(widthM)} × ${fmt(heightM)} m`;
}

export function calculateVolumeM3(lengthM: number, widthM: number, heightM: number): number {
  return cleanFloat(lengthM * widthM * heightM);
}

