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

rm -rf "$out"
mkdir -p "$out"

# 1. The Swift port of the widgets' logic draws what C# draws (Fixtures/expected.txt, written by the C# tests).
xcrun swiftc -O "$here/Checks/main.swift" "$here/Sources/Snapshot.swift" "$here/Sources/WidgetLogic.swift" -o "$out/check"
"$out/check" "$here/Fixtures"

# 2. The extension: the app's version, so iOS doesn't warn about a mismatch.
version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$root/Directory.Build.props" | head -n 1)"
build="$(sed -n 's:.*<ApplicationVersion>\(.*\)</ApplicationVersion>.*:\1:p' "$root/src/OnCue.App/OnCue.App.csproj" | head -n 1)"
xcodegen generate --spec "$here/project.yml" --project "$out" --quiet

for sdk in iphoneos iphonesimulator; do
  xcodebuild -project "$out/OnCueWidgets.xcodeproj" -target OnCueWidgets -configuration Release -sdk "$sdk" \
    SYMROOT="$out" OBJROOT="$out/obj" ONCUE_VERSION="${version:-1.0}" ONCUE_BUILD="${build:-1}" \
    CODE_SIGNING_ALLOWED=NO CODE_SIGNING_REQUIRED=NO -quiet build
done

appex="$out/Release-iphoneos/OnCueWidgets.appex"
test -x "$appex/OnCueWidgets" || { echo "::error::OnCueWidgets.appex wasn't built"; exit 1; }
/usr/libexec/PlistBuddy -c 'Print :NSExtension:NSExtensionPointIdentifier' "$appex/Info.plist"
# App Intents metadata (the Tasks widget's check) is only made by Xcode's build.
test -d "$appex/Metadata.appintents" || echo "::warning::OnCueWidgets.appex has no App Intents metadata: the task check won't work"
ls "$appex"
echo "Built $appex"
