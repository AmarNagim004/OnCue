#!/bin/bash
# Builds OnCueAlarmKit.xcframework (iPhone + simulator) from OnCueAlarmKit.swift with swiftc. No Xcode project:
# the framework is one Swift file behind a C interface. Needs a Mac with Xcode 26 or later (the AlarmKit SDK);
# GitHub's xcode-27 runner runs it before building the app (see .github/workflows/ios-*.yml).
#
#   src/OnCue.AlarmKit/build.sh            -> src/OnCue.AlarmKit/build/OnCueAlarmKit.xcframework
#
# OnCue.App.csproj links the xcframework when it exists; without it the app builds with the notification chain only.
set -euo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
out="$here/build"
name=OnCueAlarmKit
min_ios=17.0 # the app's minimum; AlarmKit itself is weak-linked and only used on iOS 26+

rm -rf "$out"
mkdir -p "$out"

# $1 sdk, $2 platform name for Info.plist, $3 folder, $4... target triples (one slice each)
build() {
  local sdk=$1 platform=$2 dir=$3
  shift 3
  local sdk_path fw slices=()
  sdk_path="$(xcrun --sdk "$sdk" --show-sdk-path)"
  fw="$out/$dir/$name.framework"
  mkdir -p "$fw"
  for target in "$@"; do
    xcrun --sdk "$sdk" swiftc \
      -target "$target" -sdk "$sdk_path" \
      -swift-version 5 -O -whole-module-optimization -parse-as-library \
      -module-name "$name" -emit-library \
      -Xlinker -install_name -Xlinker "@rpath/$name.framework/$name" \
      -Xlinker -weak_framework -Xlinker AlarmKit \
      -o "$out/$dir/$name-$target.dylib" \
      "$here/$name.swift"
    slices+=("$out/$dir/$name-$target.dylib")
  done
  xcrun lipo -create "${slices[@]}" -output "$fw/$name"

  cat > "$fw/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleDevelopmentRegion</key><string>en</string>
  <key>CFBundleExecutable</key><string>$name</string>
  <key>CFBundleIdentifier</key><string>com.oncue.app.alarmkit</string>
  <key>CFBundleInfoDictionaryVersion</key><string>6.0</string>
  <key>CFBundleName</key><string>$name</string>
  <key>CFBundlePackageType</key><string>FMWK</string>
  <key>CFBundleShortVersionString</key><string>1.0</string>
  <key>CFBundleVersion</key><string>1</string>
  <key>CFBundleSupportedPlatforms</key><array><string>$platform</string></array>
  <key>MinimumOSVersion</key><string>$min_ios</string>
</dict>
</plist>
PLIST
}

build iphoneos iPhoneOS ios "arm64-apple-ios$min_ios"
build iphonesimulator iPhoneSimulator sim "arm64-apple-ios$min_ios-simulator" "x86_64-apple-ios$min_ios-simulator"

xcodebuild -create-xcframework \
  -framework "$out/ios/$name.framework" \
  -framework "$out/sim/$name.framework" \
  -output "$out/$name.xcframework"

# What the app will import: the five C entry points, and AlarmKit as a weak (optional) dependency.
nm -gU "$out/ios/$name.framework/$name" | grep oncue_alarmkit_
otool -L "$out/ios/$name.framework/$name"
otool -l "$out/ios/$name.framework/$name" | grep -A2 LC_LOAD_WEAK_DYLIB | grep -i alarmkit \
  || echo "::warning::AlarmKit is not weak-linked: the app may not start on iOS < 26"
echo "Built $out/$name.xcframework"

# M26 (DECISIONS §34): the App Intents metadata for OpenOnCueIntent (Stop opens OnCue). Only Xcode's build extracts it,
# so a stub app of this same module is built (IntentsStub/, XcodeGen) and its Metadata.appintents kept per SDK in
# build/intents/<sdk>/. OnCue.App.csproj puts it into OnCue.app; the app only uses the intent when it's there. A
# failure here costs that one feature (the follow-ups still enforce the mission), so it warns instead of failing.
intents() {
  command -v xcodegen >/dev/null || { echo "::warning::xcodegen not found: no App Intents metadata (Stop won't open OnCue)"; return 1; }
  local stub="$here/IntentsStub"
  rm -rf "$stub/OnCueIntentsStub.xcodeproj"
  xcodegen generate --spec "$stub/project.yml" --project "$stub" --quiet
  for sdk in iphoneos iphonesimulator; do
    xcodebuild -project "$stub/OnCueIntentsStub.xcodeproj" -target OnCueIntentsStub -configuration Release -sdk "$sdk" \
      SYMROOT="$out/stub" OBJROOT="$out/stub/obj" CODE_SIGNING_ALLOWED=NO CODE_SIGNING_REQUIRED=NO -quiet build
    local meta="$out/stub/Release-$sdk/OnCueIntentsStub.app/Metadata.appintents"
    test -f "$meta/extract.actionsdata" || { echo "::warning::The stub app has no App Intents metadata ($sdk)"; return 1; }
    grep -q OpenOnCueIntent "$meta/extract.actionsdata" || { echo "::warning::Metadata.appintents doesn't list OpenOnCueIntent ($sdk)"; return 1; }
    mkdir -p "$out/intents/$sdk"
    cp -R "$meta" "$out/intents/$sdk/"
  done
  rm -rf "$stub/OnCueIntentsStub.xcodeproj"
  ls -R "$out/intents"
  # What iOS will read: the intent, its module and its parameter.
  python3 -c 'import json,sys; d=json.load(open(sys.argv[1])); [print("intent:", a.get("identifier"), a.get("mangledTypeName") or a.get("fullyQualifiedTypeName"), "openAppWhenRun:", a.get("openAppWhenRun")) for a in d.get("actions", {}).values()]' \
    "$out/intents/iphoneos/Metadata.appintents/extract.actionsdata" || true
}
if ! intents; then
  rm -rf "$out/intents"
fi
