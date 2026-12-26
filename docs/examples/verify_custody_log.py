#!/usr/bin/env python3
"""Independent verifier for CustodyChain custody logs (standard library only).

It re-computes every event hash from the fields returned by the API and checks the links between
consecutive events, without trusting the server's own verification endpoint.

    curl -s -H "Authorization: Bearer $TOKEN" http://localhost:5000/api/evidence/<id>/custody | python3 verify_custody_log.py
    python3 verify_custody_log.py events.json

The format it implements is specified in docs/custody-log.md.
"""
import hashlib
import json
import re
import sys

GENESIS = "0" * 64
TIMESTAMP = re.compile(r"^(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d)(?:\.(\d{1,7}))?(?:Z|\+00:00)$")


def canonical_timestamp(value: str) -> str:
    match = TIMESTAMP.match(value)
    if not match:
        raise ValueError(f"unsupported timestamp {value!r}")
    fraction = (match.group(2) or "").ljust(6, "0")[:6]
    return f"{match.group(1)}.{fraction}Z"


def canonical_bytes(event: dict) -> bytes:
    body = {
        "action": event["action"],
        "actor": event["actor"],
        "caseFileId": event["caseFileId"],
        "details": event["details"],
        "evidenceItemId": event["evidenceItemId"],
        "id": event["id"],
        "occurredAt": canonical_timestamp(event["occurredAt"]),
        "previousHash": event["previousHash"],
        "sequence": event["sequence"],
    }
    # Sorted keys, no whitespace, raw UTF-8: exactly the rules of docs/custody-log.md.
    return json.dumps(body, ensure_ascii=False, sort_keys=True, separators=(",", ":")).encode("utf-8")


def verify(events: list) -> list:
    problems = []
    previous = None
    for event in events:
        seq = event["sequence"]
        if hashlib.sha256(canonical_bytes(event)).hexdigest() != event["hash"]:
            problems.append(f"#{seq}: stored hash does not match the content (event was altered)")
        if previous is not None and seq == previous["sequence"] + 1 and event["previousHash"] != previous["hash"]:
            problems.append(f"#{seq}: previousHash does not match the hash of #{previous['sequence']}")
        if seq == 1 and event["previousHash"] != GENESIS:
            problems.append("#1: the first event must point at the all-zero genesis hash")
        previous = event
    return problems


def main() -> int:
    source = open(sys.argv[1], encoding="utf-8") if len(sys.argv) > 1 else sys.stdin
    events = sorted(json.load(source), key=lambda e: e["sequence"])
    problems = verify(events)
    if problems:
        print("TAMPERED")
        for problem in problems:
            print("  -", problem)
        return 1
    print(f"OK: {len(events)} events verified (sequences {events[0]['sequence']}..{events[-1]['sequence']})")
    return 0


if __name__ == "__main__":
    sys.exit(main())
