#!/bin/bash
# Builds OnCue's widget extension (M25): OnCueWidgets.appex for iPhone and simulator, from project.yml (XcodeGen).
# Needs a Mac with Xcode and XcodeGen; GitHub's xcode-27 runner runs it after the AlarmKit bridge
# (.github/workflows/ios-*.yml).
#
#   src/OnCue.Widgets/build.sh   -> src/OnCue.Widgets/build/Release-iphoneos/OnCueWidgets.appex
#                                   src/OnCue.Widgets/build/Release-iphonesimulator/OnCueWidgets.appex
#
# OnCue.App.csproj embeds the appex when it exists (AdditionalAppExtensions); without it the app builds without
# widgets. Unsigned here: the sideload workflow ad-hoc signs it with OnCueWidgets.entitlements (the App Group).
set -euo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$here/../.." && pwd)"
out="$here/build"

rm -rf "$out" "$here/OnCueWidgets.xcodeproj"
mkdir -p "$out"
# A failed build leaves no half-made appex behind (the app would embed it and fail to package).
trap 'rm -rf "$out/Release-iphoneos" "$out/Release-iphonesimulator"' ERR

# 1. The Swift port of the widgets' logic draws what C# draws (Fixtures/expected.txt, written by the C# tests).
xcrun swiftc -O "$here/Checks/main.swift" "$here/Sources/Snapshot.swift" "$here/Sources/WidgetLogic.swift" -o "$out/check"
"$out/check" "$here/Fixtures"

# 2. The extension: the app's version, so iOS doesn't warn about a mismatch.
version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$root/Directory.Build.props" | head -n 1)"
build="$(sed -n 's:.*<ApplicationVersion>\(.*\)</ApplicationVersion>.*:\1:p' "$root/src/OnCue.App/OnCue.App.csproj" | head -n 1)"
# Generated next to project.yml (gitignored), so its relative paths (Info.plist, entitlements) resolve from there.
xcodegen generate --spec "$here/project.yml" --project "$here" --quiet

for sdk in iphoneos iphonesimulator; do
  xcodebuild -project "$here/OnCueWidgets.xcodeproj" -target OnCueWidgets -configuration Release -sdk "$sdk" \
    SYMROOT="$out" OBJROOT="$out/obj" ONCUE_VERSION="${version:-1.0}" ONCUE_BUILD="${build:-1}" \
    CODE_SIGNING_ALLOWED=NO CODE_SIGNING_REQUIRED=NO -quiet build
done

appex="$out/Release-iphoneos/OnCueWidgets.appex"
for dir in "$appex" "$out/Release-iphonesimulator/OnCueWidgets.appex"; do
  test -x "$dir/OnCueWidgets" || { echo "::error::$dir wasn't built"; false; }
  /usr/libexec/PlistBuddy -c 'Print :NSExtension:NSExtensionPointIdentifier' "$dir/Info.plist"
done
# App Intents metadata (the Tasks widget's check) is only made by Xcode's build.
test -d "$appex/Metadata.appintents" || echo "::warning::OnCueWidgets.appex has no App Intents metadata: the task check won't work"
ls "$appex"
echo "Built $appex"
