import test from "node:test";
import assert from "node:assert/strict";
import { metresToMm, mmToMetres, calculateVolumeM3, formatDimensionsM } from "./units.ts";

test("m <-> mm conversions match standard without float artifacts", () => {
  assert.equal(metresToMm(7), 7000);
  assert.equal(metresToMm(2.5), 2500);
  assert.equal(metresToMm(2.8), 2800);
  assert.equal(metresToMm(0.4401), 440.1);
  assert.equal(metresToMm(0.12345), 123.45);

  assert.equal(mmToMetres(7000), 7);
  assert.equal(mmToMetres(2500), 2.5);
  assert.equal(mmToMetres(2800), 2.8);
  assert.equal(mmToMetres(440.1), 0.4401);
  assert.equal(mmToMetres(123.45), 0.12345);
});

test("known measurement volume calculation in metres", () => {
  const vol = calculateVolumeM3(0.4401, 0.3616, 0.4086);
  assert.equal(vol, 0.065025);
  assert.equal(formatDimensionsM(0.4401, 0.3616, 0.4086), "0.4401 × 0.3616 × 0.4086 m");
});
