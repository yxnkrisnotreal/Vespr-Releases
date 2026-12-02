#!/bin/sh
# Build step: fetches llama.cpp release b11887 (the build the Windows app pins), checks its SHA-256,
# and embeds it for real-iPhone builds. That release has no iOS Simulator slice, which is why this is
# not a Swift package: Xcode refuses to build a simulator app against a package without one.
set -eu
TAG=b11887
SHA=85aa7c9195918470c2de8dadf432bd8d01f5f7de2a4e65c1014491880ce673b6
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
XCF="$ROOT/Vendor/llama.xcframework"

if [ ! -d "$XCF" ]; then
  TMP="$(mktemp -d)"
  trap 'rm -rf "$TMP"' EXIT
  echo "Downloading llama.cpp $TAG…"
  curl -fsSL -o "$TMP/llama.zip" "https://github.com/ggml-org/llama.cpp/releases/download/$TAG/llama-$TAG-xcframework.zip"
  echo "$SHA  $TMP/llama.zip" | shasum -a 256 -c - >/dev/null || { echo "error: llama.cpp $TAG download failed its checksum"; exit 1; }
  unzip -q "$TMP/llama.zip" -d "$TMP"
  mkdir -p "$ROOT/Vendor"
  mv "$TMP/build-apple/llama.xcframework" "$XCF"
fi

if [ "${PLATFORM_NAME:-}" = iphoneos ]; then
  DEST="$TARGET_BUILD_DIR/$FRAMEWORKS_FOLDER_PATH"
  mkdir -p "$DEST"
  rsync -a --delete --exclude Headers --exclude Modules "$XCF/ios-arm64/llama.framework" "$DEST/"
  if [ "${CODE_SIGNING_ALLOWED:-NO}" = YES ] && [ -n "${EXPANDED_CODE_SIGN_IDENTITY:-}" ]; then
    codesign --force --sign "$EXPANDED_CODE_SIGN_IDENTITY" "$DEST/llama.framework"
  fi
fi
