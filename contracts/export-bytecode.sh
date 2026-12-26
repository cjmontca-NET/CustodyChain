#!/usr/bin/env bash
# Writes the creation bytecode of EvidenceAnchor where the .NET deployer embeds it.
# CI re-runs this and fails if the committed file differs (contract changed without refreshing it).
set -euo pipefail
cd "$(dirname "$0")"
forge build --silent
out="../src/Evidence.Infrastructure/Blockchain/EvidenceAnchor.bytecode"
mkdir -p "$(dirname "$out")"
jq -r '.bytecode.object' out/EvidenceAnchor.sol/EvidenceAnchor.json | tr -d '\n' > "$out"
echo "wrote $out ($(wc -c < "$out") chars)"
