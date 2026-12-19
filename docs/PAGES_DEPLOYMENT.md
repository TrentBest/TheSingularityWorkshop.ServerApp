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

## Deployment authorization

A successful Pages build is an artifact, not a deployment. The deploy job runs only for an explicit `workflow_dispatch` on `development` with `deploy: true`, after the build succeeds. Do not remove this owner-authorization gate or infer a live public route from a green artifact build.

After an authorized deployment, independently inspect the public route and compare its served provenance with the intended source SHA before calling it deployed.

## StoryBuilder coordination

StoryBuilder owns canonical Workshop destinations, scene/beat identity, chronology, and visitor handoff. ServerApp may present the host and Operations Control Room domain in its own experience, but it must consume StoryBuilder's authored identity and must not mint competing canonical place or scene IDs.

## Evidence boundaries

- A manifest describes the authored static experience; it is not live service telemetry.
- Browser simulations do not execute the C# host or mutate authoritative runtime state.
- Host and identity integration claims require exact-source tests and must remain distinct from Pages presentation.
- Public Pages availability does not imply a public ServerApp listener, production identity provider, or remotely reachable operations API.


## Development preview publication

Every push to `development` deploys automatically only after the Pages manifest/link/browser checks, exact-source ServerApp CI, and canonical `development` + `master` branch-pair gate pass. Pull requests build review artifacts without deployment. Manual dispatch with `deploy: true` remains available for a deliberate redeployment.
