# ServerApp Pages build and publication

## What the public experience is

The Operations Control Room is a static, evidence-oriented explanation of ServerApp's host domain. GitHub Pages does not run ServerApp, authenticate operators, execute roles, or expose live fleet telemetry. The Operations Control Room's status and lifecycle interactions are a browser teaching surface backed by an explicit evidence manifest.

## Build gates

The Pages workflow on `development`:

1. Validates `site/operations/experience.manifest.json` and stamps the exact source/run provenance.
2. Adds the Workshop Jazz Hands mark to every published HTML page.
3. Validates local `href`, `src`, and `poster` targets and in-site fragment anchors with `tests/validate-pages-links.py`.
4. Runs the pinned Chromium/Playwright browser acceptance suite.
5. Uploads the static `site/` artifact.

The local-route validator uses Python's standard library and performs no network requests. It does not certify external destinations or remote assets. The browser acceptance suite remains the separate check for the actual visitor interactions.

## Development preview publication

Every push to `development` deploys automatically after the Pages manifest/link/browser checks and exact-source ServerApp CI succeed. Pull requests build review artifacts without deployment. The separate Sith Policy workflow reports branch-governance status, but branch cleanup is not a prerequisite for an explicitly authorized development preview. Manual dispatch with `deploy: true` remains available for a deliberate redeployment.

After deployment, independently inspect the public route and compare its served provenance with the intended source SHA before claiming public-route verification.

## StoryBuilder coordination

StoryBuilder owns canonical Workshop destinations, scene/beat identity, chronology, and visitor handoff. ServerApp may present the host and Operations Control Room domain in its own experience, but it must consume StoryBuilder's authored identity and must not mint competing canonical place or scene IDs.

## Evidence boundaries

- A manifest describes the authored static experience; it is not live service telemetry.
- Browser simulations do not execute the C# host or mutate authoritative runtime state.
- Host and identity integration claims require exact-source tests and must remain distinct from Pages presentation.
- Public Pages availability does not imply a public ServerApp listener, production identity provider, or remotely reachable operations API.



