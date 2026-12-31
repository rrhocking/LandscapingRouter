#!/usr/bin/env bash
# Checks that a deployed copy of the site is alive and can read its database.
# Used by the Deploy demo workflow, before and after a rollback.
#
# Usage:  SMOKE_BASE_URL=https://example.azurewebsites.net bash .github/scripts/smoke-test.sh
# Optional: SMOKE_ATTEMPTS (default 12) and SMOKE_WAIT_SECONDS (default 10) between attempts.
set -u

base="${SMOKE_BASE_URL:?Set SMOKE_BASE_URL to the site address, starting with https://}"
base="${base%/}"
attempts="${SMOKE_ATTEMPTS:-12}"
wait_seconds="${SMOKE_WAIT_SECONDS:-10}"
page="$(mktemp)"
trap 'rm -f "$page"' EXIT

# check PATH [TEXT]: passes when the page answers 200 and, if TEXT is given, contains it.
# Retries, because a freshly deployed app takes a little while to start.
check() {
  local path="$1" text="${2:-}" attempt code
  for attempt in $(seq 1 "$attempts"); do
    code="$(curl -s -o "$page" -w '%{http_code}' --max-time 20 "$base$path" || true)"
    if [ "$code" = "200" ] && { [ -z "$text" ] || grep -qF -- "$text" "$page"; }; then
      echo "OK   $path"
      return 0
    fi
    echo "Attempt $attempt of $attempts: $path answered HTTP ${code:-none}${text:+ or did not contain the expected text}"
    sleep "$wait_seconds"
  done
  echo "FAIL $path"
  return 1
}

# /health: the app is running.
# /: the Month plan page renders, which reads the database.
# /week: the Week plan page renders, which reads the database too.
# /day: the Day plan page renders, which reads the database too.
# /customers: the Customers page renders, which reads the database too.
check /health &&
check / '>Month plan</h1>' &&
check /week '>Week plan</h1>' &&
check /day '>Day plan</h1>' &&
check /customers '>Customers</h1>'
