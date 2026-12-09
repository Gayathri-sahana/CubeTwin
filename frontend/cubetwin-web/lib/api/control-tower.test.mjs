import test from "node:test";
import assert from "node:assert/strict";
import { register } from "node:module";
import path from "node:path";
import { pathToFileURL } from "node:url";

const rootUrl = pathToFileURL(path.resolve(import.meta.dirname, "../..") + "/").href;
register(
  `data:text/javascript,export function resolve(specifier, context, next) {
    if (specifier.startsWith("@/")) {
      const target = new URL(specifier.slice(2), ${JSON.stringify(rootUrl)}).href;
      return next(target.endsWith(".ts") ? target : target + ".ts", context);
    }
    return next(specifier, context);
  }`,
);

const {
  askControlTowerAi,
  explainControlTowerException,
  getControlTowerRecommendations,
} = await import("./control-tower.ts");

test("control tower Phase 6C API helpers handle success, empty, and error states", async () => {
  const originalFetch = globalThis.fetch;

  try {
    // 1. Success state for recommendations (including empty lists)
    globalThis.fetch = async (url) => {
      assert.ok(String(url).endsWith("/api/control-tower/recommendations"));
      return new Response(
        JSON.stringify({
          urgentRecommendations: [],
          optimizationSuggestions: [],
          provider: "Deterministic",
          model: "C#-Analyzer",
          isLlmGenerated: false,
          generatedAtUtc: "2026-12-04T17:00:00Z",
        }),
        { status: 200, headers: { "Content-Type": "application/json" } },
      );
    };

    const recs = await getControlTowerRecommendations();
    assert.deepEqual(recs.urgentRecommendations, []);
    assert.deepEqual(recs.optimizationSuggestions, []);

    // 2. Success state for explainControlTowerException (URL-encodes colons + CSRF pre-fetch)
    globalThis.fetch = async (url, init) => {
      if (String(url).endsWith("/api/auth/csrf")) {
        assert.equal(init?.method, "GET");
        return new Response(
          JSON.stringify({ token: "test-csrf-token" }),
          { status: 200, headers: { "Content-Type": "application/json" } },
        );
      }
      assert.equal(init?.method, "POST");
      assert.equal(new Headers(init?.headers).get("X-CSRF-TOKEN"), "test-csrf-token");
      assert.ok(String(url).includes("PARCEL_EXCEPTION%3AParcel%3A123"));
      return new Response(
        JSON.stringify({
          exceptionId: "PARCEL_EXCEPTION:Parcel:123",
          ruleCode: "PARCEL_EXCEPTION",
          entityId: "123",
          entityDisplayName: "P-123",
          urgency: "Critical",
          confirmedFacts: ["Fact 1"],
          potentialImpacts: ["Impact 1"],
          rootCauseAnalysis: "Root cause",
          operationalImpact: "Operational impact",
          recommendedResolution: ["Step 1"],
          provider: "Gemini",
          model: "gemini-3.5-flash-lite",
          isLlmGenerated: true,
          generatedAtUtc: "2026-12-04T17:00:00Z",
        }),
        { status: 200, headers: { "Content-Type": "application/json" } },
      );
    };

    const explained = await explainControlTowerException("PARCEL_EXCEPTION:Parcel:123");
    assert.equal(explained.isLlmGenerated, true);
    assert.equal(explained.urgency, "Critical");

    // 3. Error state for askControlTowerAi
    globalThis.fetch = async (url) => {
      if (String(url).endsWith("/api/auth/csrf")) {
        return new Response(
          JSON.stringify({ token: "test-csrf-token" }),
          { status: 200, headers: { "Content-Type": "application/json" } },
        );
      }
      return new Response(
        JSON.stringify({ title: "Server error", detail: "Backend unavailable." }),
        { status: 500, headers: { "Content-Type": "application/json" } },
      );
    };

    await assert.rejects(
      () => askControlTowerAi({ question: "Status?" }),
      /Backend unavailable/,
    );
  } finally {
    globalThis.fetch = originalFetch;
  }
});
