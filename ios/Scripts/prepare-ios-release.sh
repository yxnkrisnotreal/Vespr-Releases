#!/bin/bash
# Run from the Mac checkout: Scripts/prepare-ios-release.sh BUILD NEW_ARCHIVE_PATH
set -euo pipefail
cd "$(dirname "$0")/.."
build=${1:?Supply the next build number}
archive=${2:?Supply a new absolute .xcarchive path}
[[ "$build" =~ ^[1-9][0-9]*$ && "$archive" = /*.xcarchive && ! -e "$archive" ]] || exit 2
xcodebuild -project Yxrvis.xcodeproj -scheme Yxrvis -configuration Release   -destination 'generic/platform=iOS' -archivePath "$archive"   CURRENT_PROJECT_VERSION="$build" SWIFT_TREAT_WARNINGS_AS_ERRORS=YES   GCC_TREAT_WARNINGS_AS_ERRORS=YES -allowProvisioningUpdates archive
app="$archive/Products/Applications/Yxrvis.app"
codesign --verify --deep --strict "$app"
[[ "$(plutil -extract CFBundleVersion raw "$app/Info.plist")" = "$build" ]]
[[ "$(plutil -extract CFBundleIdentifier raw "$app/Info.plist")" = app.yxrvis.Yxrvis ]]
framework="$app/Frameworks/llama.framework/llama"
symbols="Vendor/llama.xcframework/ios-arm64/dSYMs/llama.dSYM"
binary_uuid=$(dwarfdump --uuid "$framework" | awk '{print $2,$3}')
symbol_uuid=$(dwarfdump --uuid "$symbols" | awk '{print $2,$3}')
[[ -n "$binary_uuid" && "$binary_uuid" = "$symbol_uuid" ]]
ditto "$symbols" "$archive/dSYMs/llama.framework.dSYM"
echo "Verified signed Vespr build $build: $archive"