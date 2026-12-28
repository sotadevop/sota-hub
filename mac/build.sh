#!/bin/sh
# Builds SotaHub.app and packs it as SotaHub.dmg, the usual Mac installer: a window with the app, an arrow and the
# Applications folder to drag it into. Only tools that come with macOS and Xcode are used.
#
# The version is the same as the Windows app's, from Directory.Build.props.
# Signed "ad hoc" (no paid Apple account), so macOS asks once before the first start. Xcode would add a permission
# for debuggers to such a build, and with that, other programs could read the GitHub sign-in out of SotaHub.
set -eu
cd "$(dirname "$0")"

version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' ../Directory.Build.props)
[ -n "$version" ] || { echo "No <Version> in Directory.Build.props"; exit 1; }

xcodebuild -quiet -project SotaHub.xcodeproj -scheme SotaHub -configuration Release \
    -derivedDataPath build -destination 'generic/platform=macOS' \
    MARKETING_VERSION="$version" CURRENT_PROJECT_VERSION="$version" \
    CODE_SIGN_IDENTITY=- CODE_SIGN_STYLE=Manual DEVELOPMENT_TEAM= CODE_SIGN_INJECT_BASE_ENTITLEMENTS=NO \
    build

# The disk's contents: the app, a shortcut to Applications and the hidden background picture
# (1x and 2x in one file, so it is sharp on Retina screens).
stage=build/dmg
rm -rf "$stage" build/SotaHub-rw.dmg SotaHub.dmg
mkdir -p "$stage/.background"
ditto build/Build/Products/Release/SotaHub.app "$stage/SotaHub.app"
ln -s /Applications "$stage/Applications"
swift installer/make-background.swift build
tiffutil -cathidpicheck build/background.png build/background@2x.png -out "$stage/.background/background.tiff"

hdiutil create -quiet -volname SotaHub -srcfolder "$stage" -fs HFS+ -format UDRW -ov build/SotaHub-rw.dmg

# Finder stores the window layout on the disk itself, and only Finder can write it. That runs on GitHub's machine
# (CI=true), not on a Mac someone is working on, where it would open Finder windows. Without it the installer still
# works, just without the arrow picture.
if [ "${CI:-}" = "true" ]; then
    device=$(hdiutil attach -readwrite -noverify -noautoopen build/SotaHub-rw.dmg | awk '/Apple_HFS/ {print $1}')
    osascript installer/layout.applescript || echo "::warning::Could not set the installer window layout; the disk image works without it."
    sync
    hdiutil detach "$device"
fi

hdiutil convert -quiet build/SotaHub-rw.dmg -format UDZO -imagekey zlib-level=9 -o SotaHub.dmg
echo "Built SotaHub.dmg $version"
