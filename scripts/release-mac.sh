#!/bin/bash
# Builds the Mac app for release and adds it to appcast.xml, Sparkle's update feed.
#
#   scripts/release-mac.sh
#
# The version comes from project.yml (CadenceMac's CFBundleShortVersionString and
# CFBundleVersion): bump both there first, since Sparkle compares CFBundleVersion.
# Makes dist/Cadence-<version>-macOS.zip (universal, signed with the Apple Development
# certificate of the team in Config/Secrets.xcconfig), signs it with the
# Sparkle key in the login Keychain, and adds an item to appcast.xml that downloads it from
# the GitHub release tagged v<version>. Then:
#   1. Create or update that release and upload the zip.
#   2. Get appcast.xml onto main. Mac apps only see the update once it's there.
set -euo pipefail

cd "$(dirname "$0")/.."
REPO_URL="https://github.com/TheBoostedNeri/Cadence"
BUILD_DIR="build/release-mac"
MIN_MACOS="26.0"

xcodegen_value() {
    # The value of $1 under CadenceMac's info properties.
    awk -v key="$1" '
        /^  CadenceMac:/ { inMac = 1 }
        inMac && $1 == key ":" { gsub(/"/, "", $2); print $2; exit }
    ' project.yml
}
VERSION=$(xcodegen_value CFBundleShortVersionString)
BUILD=$(xcodegen_value CFBundleVersion)
[[ -n "$VERSION" && -n "$BUILD" ]] || { echo "Couldn't read the Mac version from project.yml" >&2; exit 1; }

if grep -q "<sparkle:version>$BUILD</sparkle:version>" appcast.xml; then
    echo "appcast.xml already has build $BUILD. Bump CFBundleVersion in project.yml first." >&2
    exit 1
fi

echo "Building Cadence $VERSION ($BUILD) for Mac…"
# Signed with the team's certificate, not ad hoc: an ad-hoc signature names one exact build,
# so after every update macOS treated Cadence as a different app and asked for the login
# keychain password before letting it read the sign-in it had saved there.
xcodebuild -scheme CadenceMac -configuration Release -destination 'generic/platform=macOS' \
    -derivedDataPath "$BUILD_DIR" ARCHS="arm64 x86_64" ONLY_ACTIVE_ARCH=NO \
    CODE_SIGN_INJECT_BASE_ENTITLEMENTS=NO -allowProvisioningUpdates -quiet build

APP="$BUILD_DIR/Build/Products/Release/Cadence.app"
BUILT_VERSION=$(/usr/libexec/PlistBuddy -c "Print CFBundleShortVersionString" "$APP/Contents/Info.plist")
BUILT_BUILD=$(/usr/libexec/PlistBuddy -c "Print CFBundleVersion" "$APP/Contents/Info.plist")
if [[ "$BUILT_VERSION" != "$VERSION" || "$BUILT_BUILD" != "$BUILD" ]]; then
    echo "The app built as $BUILT_VERSION ($BUILT_BUILD). Run xcodegen after changing project.yml." >&2
    exit 1
fi

if ! codesign -d -r- "$APP" 2>&1 | grep -q 'anchor apple generic'; then
    echo "The app isn't signed with an Apple certificate. Check DEVELOPMENT_TEAM in Config/Secrets.xcconfig." >&2
    exit 1
fi

ZIP_NAME="Cadence-$VERSION-macOS.zip"
mkdir -p dist
rm -f "dist/$ZIP_NAME"
ditto -c -k --keepParent "$APP" "dist/$ZIP_NAME"

SIGN_UPDATE="$BUILD_DIR/SourcePackages/artifacts/sparkle/Sparkle/bin/sign_update"
# Prints: sparkle:edSignature="…" length="…"
SIGNATURE=$("$SIGN_UPDATE" "dist/$ZIP_NAME")

ITEM="    <item>
      <title>$VERSION</title>
      <pubDate>$(LC_ALL=C date -u '+%a, %d %b %Y %H:%M:%S +0000')</pubDate>
      <sparkle:version>$BUILD</sparkle:version>
      <sparkle:shortVersionString>$VERSION</sparkle:shortVersionString>
      <sparkle:minimumSystemVersion>$MIN_MACOS</sparkle:minimumSystemVersion>
      <sparkle:fullReleaseNotesLink>$REPO_URL/releases/tag/v$VERSION</sparkle:fullReleaseNotesLink>
      <enclosure url=\"$REPO_URL/releases/download/v$VERSION/$ZIP_NAME\" type=\"application/octet-stream\" $SIGNATURE/>
    </item>"

# Newest first: the item goes right after the marker comment.
ITEM="$ITEM" perl -0pi -e 's/(<!-- Newest first\.[^\n]*\n)/$1$ENV{ITEM}\n/' appcast.xml
xmllint --noout appcast.xml

echo
echo "Made dist/$ZIP_NAME and added it to appcast.xml."
echo "Next: upload the zip to the v$VERSION release, then get appcast.xml onto main."
