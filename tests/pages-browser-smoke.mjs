import assert from "node:assert/strict";
import { chromium } from "playwright";

const baseUrl = "http://127.0.0.1:4173";
const browser = await chromium.launch({ headless: true });
const pageErrors = [];

try {
  const desktop = await browser.newPage({ viewport: { width: 1440, height: 900 } });
  desktop.on("pageerror", error => pageErrors.push(error.message));
  await desktop.goto(`${baseUrl}/operations/`, { waitUntil: "networkidle" });
  await desktop.waitForFunction(() => document.documentElement.dataset.experienceManifest === "loaded");
  await desktop.waitForFunction(() => document.querySelector("#snapshot-label")?.textContent.includes("Pages build"));
  await desktop.locator("#cinematic").waitFor({ state: "visible" });

  assert.equal(await desktop.locator("#topology-map .node").count(), 8, "all topology stations should render");
  const manifestCounts = await desktop.evaluate(async () => {
    const response = await fetch("/operations/experience.manifest.json");
    if (!response.ok) throw new Error("experience manifest could not be fetched");
    const manifest = await response.json();
    return {
      statusCards: manifest.statusCards?.length ?? 0,
      evidenceChecks: manifest.evidenceChecks?.length ?? 0
    };
  });
  assert.ok(manifestCounts.statusCards >= 16, "the manifest should retain the railway recovery status card");
  assert.ok(manifestCounts.evidenceChecks >= 25, "the manifest should retain the railway recovery evidence gate");
  assert.equal(await desktop.locator("#status-grid .status").count(), manifestCounts.statusCards,
    "every manifest status card should render");
  const statusTitles = await desktop.locator("#status-grid .status h3").allTextContents();
  assert.ok(statusTitles.some(title => title.trim().toLowerCase() === "ciai provider evidence verification"),
    "the current provider-evidence verification card should render");
  assert.ok(statusTitles.some(title => title.trim().toLowerCase() === "railway physics session recovery"),
    "the Physics-backed railway restart/replay card should render");
  const evidenceLabels = await desktop.locator("#evidence-checks .check").allTextContents();
  assert.ok(evidenceLabels.some(label => label.toLowerCase().includes("railway session seed")),
    "the railway session seed and deterministic replay evidence gate should render");
  assert.equal(await desktop.locator("#work-flow .work-step").count(), 4, "the bounded work lifecycle should render");
  assert.equal(await desktop.locator("#evidence-checks .check").count(), manifestCounts.evidenceChecks,
    "every manifest evidence gate should render");
  assert.equal(await desktop.locator("#snapshot-label a").count(), 2, "build and source provenance links should render");

  const evidenceLinks = await desktop.locator("#status-grid a, #evidence-checks a, #navigation-links a, #authority-panel a").evaluateAll(
    anchors => anchors.map(anchor => anchor.href)
  );
  assert.ok(evidenceLinks.every(href => href.startsWith("https://") || new URL(href).origin === new URL(baseUrl).origin),
    "evidence and navigation links must use HTTPS or the local site origin");

  await desktop.locator("#cine-skip").click();
  await desktop.locator("#cinematic").waitFor({ state: "hidden" });
  await desktop.locator("#replay-intro").click();
  await desktop.locator("#cinematic").waitFor({ state: "visible" });
  await desktop.locator("#cine-skip").click();
  await desktop.locator("#cinematic").waitFor({ state: "hidden" });

  await desktop.setViewportSize({ width: 1365, height: 720 });
  let dimensions = await desktop.evaluate(() => ({
    viewport: window.innerWidth,
    document: document.documentElement.scrollWidth
  }));
  assert.ok(dimensions.document <= dimensions.viewport, `short desktop viewport must not overflow horizontally: ${JSON.stringify(dimensions)}`);

  await desktop.setViewportSize({ width: 390, height: 844 });
  dimensions = await desktop.evaluate(() => ({
    viewport: window.innerWidth,
    document: document.documentElement.scrollWidth
  }));
  assert.ok(dimensions.document <= dimensions.viewport, `mobile viewport must not overflow horizontally: ${JSON.stringify(dimensions)}`);
  assert.ok(await desktop.locator("#status-grid").isVisible(), "operations evidence remains visible after the opening");

  const reducedContext = await browser.newContext({
    viewport: { width: 390, height: 844 },
    reducedMotion: "reduce"
  });
  const reduced = await reducedContext.newPage();
  reduced.on("pageerror", error => pageErrors.push(error.message));
  await reduced.goto(`${baseUrl}/operations/`, { waitUntil: "networkidle" });
  await reduced.waitForFunction(() => document.documentElement.dataset.experienceManifest === "loaded");
  await reduced.waitForFunction(() => !document.querySelector("#cine-enter")?.hidden);
  assert.equal(await reduced.evaluate(() => window.matchMedia("(prefers-reduced-motion: reduce)").matches), true);
  assert.equal(await reduced.locator("#cine-step").textContent(), "STATIC INTRODUCTION · REDUCED MOTION");
  assert.equal(await reduced.locator("#cinematic").getAttribute("aria-modal"), "true");

  await reduced.keyboard.press("Shift+Tab");
  assert.equal(await reduced.evaluate(() => document.activeElement?.id), "cine-enter",
    "Shift+Tab from the first visible dialog control should wrap to the last");
  await reduced.keyboard.press("Tab");
  assert.equal(await reduced.evaluate(() => document.activeElement?.id), "cine-skip",
    "Tab from the last visible dialog control should wrap to the first");
  await reduced.keyboard.press("Escape");
  await reduced.locator("#cinematic").waitFor({ state: "hidden" });
  assert.equal(await reduced.evaluate(() => document.activeElement?.id), "replay-intro",
    "closing the opening should return focus to the replay control");

  await reducedContext.close();
  assert.deepEqual(pageErrors, [], "the experience must not emit uncaught browser errors");
  console.log("ServerApp Pages browser acceptance passed: manifest, provenance, manifest-sized status/evidence collections, Skip/Replay, short desktop, mobile, reduced motion, dialog keyboard loop, and focus restoration.");
} finally {
  await browser.close();
}
