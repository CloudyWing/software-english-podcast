#!/usr/bin/env bash
# Restores the cue cache (cue-cache-NN.flac and cue-cache-NN.json) from GitHub Release assets into one directory.
#
# A cue cache is a FLAC and a JSON index that only work as a pair, and an interrupted upload can leave a Release with a
# FLAC next to an old or missing index. Every episode is therefore restored from exactly one source, never from a mix.
# The sources are tried in this order: the target tag, then the version tags with a lower version than the target in
# descending version order (at most --max-earlier of them). Newer version tags are never used as a source.
# Each source is downloaded into its own directory and verified with the synthesis tool's own cache loader
# (verify-cache). The first source that holds a complete, verified pair for an episode wins, and only the episodes
# that are still unresolved are downloaded from the next source.
#
# Usage:
#   restore-cue-cache.sh --tag <tag> --tool <PodcastSynthesis.dll> --episodes "01 02 ..." [--cache-dir <dir>]
#       [--work-dir <dir>] [--hash-manifest <file>] [--max-earlier <n>]
#
#   --tag            Release that is the restore target (its own pairs are preferred).
#   --tool           Published PodcastSynthesis.dll, run with dotnet.
#   --episodes       Two digit episode numbers to restore, separated by spaces.
#   --cache-dir      Directory that receives the restored pairs (default cue-cache). It is emptied first.
#   --work-dir       Scratch directory for the downloads (default /tmp/cue-cache-restore). It is emptied first.
#   --hash-manifest  File that receives 'sha256sum' lines for the pairs that were taken from --tag, so that the upload
#                    step can skip pairs that synthesis left unchanged.
#   --max-earlier    How many version tags below --tag may be used as sources (default 5).
#
# Needs gh (GH_TOKEN), dotnet, git (version tags) and sha256sum. Exit code 0 also when no pair could be restored,
# because the cues are then synthesized again. A failing verify-cache (for example ffmpeg missing) ends the script.
set -euo pipefail

TAG=""
TOOL=""
EPISODES=""
CACHE_DIR="cue-cache"
WORK_DIR="/tmp/cue-cache-restore"
MANIFEST=""
MAX_EARLIER=5

while [ $# -gt 0 ]; do
  case "$1" in
    --tag) TAG="${2:-}"; shift 2 ;;
    --tool) TOOL="${2:-}"; shift 2 ;;
    --episodes) EPISODES="${2:-}"; shift 2 ;;
    --cache-dir) CACHE_DIR="${2:-}"; shift 2 ;;
    --work-dir) WORK_DIR="${2:-}"; shift 2 ;;
    --hash-manifest) MANIFEST="${2:-}"; shift 2 ;;
    --max-earlier) MAX_EARLIER="${2:-}"; shift 2 ;;
    *) echo "Unknown argument: $1" >&2; exit 2 ;;
  esac
done

if [ -z "$TAG" ] || [ -z "$TOOL" ] || [ -z "$EPISODES" ]; then
  echo "--tag, --tool and --episodes are required." >&2
  exit 2
fi
if ! [[ "$MAX_EARLIER" =~ ^[0-9]+$ ]]; then
  echo "--max-earlier must be a non-negative integer. Received: $MAX_EARLIER" >&2
  exit 2
fi

rm -rf "$CACHE_DIR" "$WORK_DIR"
mkdir -p "$CACHE_DIR" "$WORK_DIR"
if [ -n "$MANIFEST" ]; then
  : > "$MANIFEST"
fi

SOURCES=("$TAG")
if [ "$MAX_EARLIER" -gt 0 ]; then
  if [[ "$TAG" =~ ^v[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
    # The target joins the list, which is sorted by version (newest first), and the sources are the tags that follow it.
    # The target is added by name so that it also counts when the checkout does not hold its tag.
    while IFS= read -r EARLIER; do
      [ -n "$EARLIER" ] && SOURCES+=("$EARLIER")
    done < <({ git tag --list; echo "$TAG"; } | grep -E '^v[0-9]+\.[0-9]+\.[0-9]+$' | sort -rVu | awk -v target="$TAG" 'found { print } $0 == target { found = 1 }' | head -n "$MAX_EARLIER" || true)
  else
    echo "$TAG is not a version tag (vX.Y.Z), so no earlier version tag is used as a source."
  fi
fi

declare -A RESOLVED=()
declare -A UNUSABLE=()
CHECKED=()

for INDEX in "${!SOURCES[@]}"; do
  SOURCE="${SOURCES[$INDEX]}"

  UNRESOLVED=()
  for NUMBER in $EPISODES; do
    if [ -z "${RESOLVED[$NUMBER]:-}" ]; then
      UNRESOLVED+=("$NUMBER")
    fi
  done
  if [ "${#UNRESOLVED[@]}" -eq 0 ]; then
    break
  fi

  SOURCE_DIR="$WORK_DIR/$INDEX-$SOURCE"
  mkdir -p "$SOURCE_DIR"
  PATTERNS=()
  for NUMBER in "${UNRESOLVED[@]}"; do
    PATTERNS+=(--pattern "cue-cache-${NUMBER}.*")
  done
  gh release download "$SOURCE" "${PATTERNS[@]}" --dir "$SOURCE_DIR" || true
  CHECKED+=("$SOURCE")

  dotnet "$TOOL" verify-cache --cache-dir "$SOURCE_DIR" > "$SOURCE_DIR.txt"

  for NUMBER in "${UNRESOLVED[@]}"; do
    if grep -qx "$NUMBER loaded" "$SOURCE_DIR.txt"; then
      cp "$SOURCE_DIR/cue-cache-${NUMBER}.flac" "$SOURCE_DIR/cue-cache-${NUMBER}.json" "$CACHE_DIR/"
      RESOLVED[$NUMBER]="$SOURCE"
      if [ "$SOURCE" = "$TAG" ] && [ -n "$MANIFEST" ]; then
        # The pair already sits in the target release. Its hashes let the upload step skip it when synthesis leaves it unchanged.
        (cd "$CACHE_DIR" && sha256sum "cue-cache-${NUMBER}.flac" "cue-cache-${NUMBER}.json") >> "$MANIFEST"
      fi
      echo "Episode $NUMBER: restored the cue cache pair from $SOURCE."
    else
      STATUS="$(grep -E "^${NUMBER} " "$SOURCE_DIR.txt" || true)"
      if [ -n "$STATUS" ]; then
        UNUSABLE[$NUMBER]=1
        echo "Episode $NUMBER: the cue cache in $SOURCE is not usable (${STATUS#* })."
      fi
    fi
  done
done

NEVER_SEEN=()
for NUMBER in $EPISODES; do
  if [ -z "${RESOLVED[$NUMBER]:-}" ]; then
    if [ -n "${UNUSABLE[$NUMBER]:-}" ]; then
      echo "Episode $NUMBER: no complete cue cache pair in ${CHECKED[*]}. Its cues will be synthesized again."
    else
      NEVER_SEEN+=("$NUMBER")
    fi
  fi
done
if [ "${#NEVER_SEEN[@]}" -gt 0 ]; then
  echo "No cue cache files in ${CHECKED[*]} for episodes: ${NEVER_SEEN[*]}."
fi

echo "Restored cache files:"
ls -l "$CACHE_DIR"
