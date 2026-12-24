#!/usr/bin/env python3
"""Validate ServerApp's static Pages experience contract and stamp build provenance."""
import json
import os
import re
from pathlib import Path
from urllib.parse import unquote, urlsplit

SITE = Path("site").resolve()
MANIFEST_PATH = SITE / "operations" / "experience.manifest.json"
PAGE_PATH = SITE / "operations" / "index.html"


def require(condition, message):
    if not condition:
        raise SystemExit(message)


def require_text(value, label):
    require(isinstance(value, str) and bool(value.strip()), f"{label} must be a non-empty string")


def require_https(value, label):
    require_text(value, label)
    parsed = urlsplit(value)
    require(parsed.scheme == "https" and bool(parsed.netloc), f"{label} must be an absolute HTTPS URL: {value}")


def validate_local_route(href, label):
    require_text(href, label)
    parsed = urlsplit(href)
    require(not parsed.scheme and not parsed.netloc, f"{label} must be a local relative route: {href}")
    relative = unquote(parsed.path or ".")
    target = (PAGE_PATH.parent / relative).resolve()
    require(target == SITE or SITE in target.parents, f"{label} escapes the Pages artifact: {href}")
    if target.is_dir():
        target = target / "index.html"
    require(target.is_file(), f"{label} points to a missing local route: {href}")


def validate_link(value, label, local=False):
    if local:
        validate_local_route(value, label)
    else:
        require_https(value, label)


def main():
    manifest = json.loads(MANIFEST_PATH.read_text(encoding="utf-8"))
    require(manifest.get("schema") == "serverapp.pages-experience.v1", "Unsupported ServerApp experience manifest schema")

    experience = manifest.get("experience", {})
    require_text(experience.get("id"), "experience.id")
    require_text(experience.get("title"), "experience.title")
    require_text(experience.get("purpose"), "experience.purpose")
    require(isinstance(experience.get("audience"), list) and experience["audience"], "experience.audience must be a non-empty array")

    runtime = manifest.get("runtime", {})
    require(runtime.get("pageMode") == "STATIC GITHUB PAGES CLIENT", "Pages pageMode must declare a static client")
    require(runtime.get("hosting") == "github-pages-static", "Pages hosting must be github-pages-static")
    require(runtime.get("serverAppConnection") == "NO LIVE SERVERAPP CONNECTION", "Pages must explicitly declare no live ServerApp connection")
    for capability in ("serverAppProcessHostedHere", "liveFleetTelemetry", "authenticatedOperations"):
        require(runtime.get(capability) is False, f"runtime.{capability} must be false until implemented and verified")
    require(runtime.get("manifestDelivery") == "static-json-build-artifact", "runtime.manifestDelivery must describe static build delivery")

    source = manifest.get("source", {})
    require(source.get("repository") == "TrentBest/TheSingularityWorkshop.ServerApp", "source.repository does not match this repository")
    require(source.get("branch") == "development", "source.branch must identify the authoritative work branch")
    for key in ("domainCharter", "experienceBrief", "aggregateStoreDesign", "railwaySession"):
        validate_link(source.get(key), f"source.{key}")

    opening = manifest.get("opening", {})
    beats = opening.get("beats", [])
    require(len(beats) == 5, "The five-beat opening sequence is incomplete")
    for index, beat in enumerate(beats):
        for key in ("step", "titleLead", "titleAccent", "copy", "kicker"):
            require_text(beat.get(key), f"opening.beats[{index}].{key}")

    required_lists = {
        "topology": ("title", "detail", 7),
        "statusCards": ("title", "value", 6),
        "workFlow": ("title", "detail", 4),
        "evidenceChecks": ("label", "state", 8),
        "navigation": ("title", "href", 5),
    }
    for key, (first, second, count) in required_lists.items():
        values = manifest.get(key, [])
        require(isinstance(values, list) and len(values) >= count, f"Manifest collection {key} must contain at least {count} entries")
        for index, item in enumerate(values):
            require_text(item.get(first), f"{key}[{index}].{first}")
            require_text(item.get(second), f"{key}[{index}].{second}")

    for index, card in enumerate(manifest["statusCards"]):
        if "href" in card:
            validate_link(card["href"], f"statusCards[{index}].href", local=not urlsplit(card["href"]).scheme)
    for index, item in enumerate(manifest["navigation"]):
        validate_link(item["href"], f"navigation[{index}].href", local=not urlsplit(item["href"]).scheme)

    authority = manifest.get("authority", {})
    for key in ("title", "detail", "linkTitle", "href"):
        require_text(authority.get(key), f"authority.{key}")
    validate_link(authority["href"], "authority.href", local=not urlsplit(authority["href"]).scheme)

    evidence = manifest.get("evidence", {})
    for section in ("latestDocumentationCheckpoint", "implementationEvidence", "hostedComponentCompletion", "pagesManifestValidation", "railwaySessionRecovery"):
        record = evidence.get(section, {})
        require(re.fullmatch(r"[0-9a-f]{40}", str(record.get("commit", ""))) is not None, f"evidence.{section}.commit must be a full commit SHA")
        validate_link(record.get("ci"), f"evidence.{section}.ci")
        require(record.get("status") in ("passed", "pending", "failed"), f"evidence.{section}.status is invalid")
        if section != "latestDocumentationCheckpoint":
            require(isinstance(record.get("claims"), list) and record["claims"], f"evidence.{section}.claims must be non-empty")

    snapshot = manifest.get("snapshot", {})
    require(re.fullmatch(r"\d{4}-\d{2}-\d{2}", str(snapshot.get("date", ""))) is not None, "snapshot.date must use YYYY-MM-DD")
    require(re.fullmatch(r"[0-9a-f]{40}", str(snapshot.get("sourceRevision", ""))) is not None, "snapshot.sourceRevision must be a full commit SHA")
    require_text(snapshot.get("label"), "snapshot.label")

    page_html = PAGE_PATH.read_text(encoding="utf-8")
    for anchor in ("status-grid", "work-flow", "evidence-checks", "authority-panel", "navigation-links", "topology-map"):
        require(f'id="{anchor}"' in page_html, f"Manifest-driven page container missing: {anchor}")

    build = {
        "schema": "serverapp.pages-build.v1",
        "repository": os.environ["REPOSITORY"],
        "sourceRef": os.environ["SOURCE_REF"],
        "sourceSha": os.environ["SOURCE_SHA"],
        "workflow": os.environ["WORKFLOW"],
        "runId": os.environ["RUN_ID"],
        "runAttempt": int(os.environ["RUN_ATTEMPT"]),
        "runUrl": f'{os.environ["SERVER_URL"]}/{os.environ["REPOSITORY"]}/actions/runs/{os.environ["RUN_ID"]}',
        "experienceManifest": "operations/experience.manifest.json",
        "experienceSchema": manifest["schema"],
    }
    (SITE / "build.json").write_text(json.dumps(build, indent=2) + "\n", encoding="utf-8")
    print("ServerApp experience manifest, evidence provenance, local routes, and static capability boundaries validated; build provenance stamped.")


if __name__ == "__main__":
    main()
