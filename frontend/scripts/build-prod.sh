#!/usr/bin/env bash
# Build the SPA for the split deployment (Cloudflare Pages + the .NET host).
# Usage: ./scripts/build-prod.sh https://your-site.runasp.net
set -euo pipefail
host="${1:?pass the API host, e.g. https://your-site.runasp.net}"
host="${host%/}"
# The hub URL is derived from VITE_API_BASE, so the socket follows the API host.
VITE_API_BASE="$host/api/v1" npm run build
echo "dist/ is ready for Cloudflare Pages, pointed at $host"
