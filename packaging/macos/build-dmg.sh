#!/usr/bin/env bash
set -euo pipefail

APP_VERSION="${1:-1.0.0}"
PUBLISH_DIR="${2:-./publish/osx-arm64}"
OUT_DIR="${3:-./dist}"
ICON_PATH="${4:-./src/PersonalRAGSystem.Presentation.Desktop/Assets/app-icon.png}"
STAGING_DIR="./dmg-staging"
APP_BUNDLE="${STAGING_DIR}/PersonalRAGSystem.app"

rm -rf "${STAGING_DIR}"
mkdir -p "${APP_BUNDLE}/Contents/MacOS"
mkdir -p "${APP_BUNDLE}/Contents/Resources"
mkdir -p "${OUT_DIR}"

cp -a "${PUBLISH_DIR}/." "${APP_BUNDLE}/Contents/MacOS/"
chmod +x "${APP_BUNDLE}/Contents/MacOS/PersonalRAGSystem.Presentation.Desktop"

if [ -f "${ICON_PATH}" ]; then
  ICONSET_DIR="./app-icon.iconset"
  rm -rf "${ICONSET_DIR}"
  mkdir -p "${ICONSET_DIR}"
  sips -z 16 16     "${ICON_PATH}" --out "${ICONSET_DIR}/icon_16x16.png" >/dev/null
  sips -z 32 32     "${ICON_PATH}" --out "${ICONSET_DIR}/icon_16x16@2x.png" >/dev/null
  sips -z 32 32     "${ICON_PATH}" --out "${ICONSET_DIR}/icon_32x32.png" >/dev/null
  sips -z 64 64     "${ICON_PATH}" --out "${ICONSET_DIR}/icon_32x32@2x.png" >/dev/null
  sips -z 128 128   "${ICON_PATH}" --out "${ICONSET_DIR}/icon_128x128.png" >/dev/null
  sips -z 256 256   "${ICON_PATH}" --out "${ICONSET_DIR}/icon_128x128@2x.png" >/dev/null
  sips -z 256 256   "${ICON_PATH}" --out "${ICONSET_DIR}/icon_256x256.png" >/dev/null
  sips -z 512 512   "${ICON_PATH}" --out "${ICONSET_DIR}/icon_256x256@2x.png" >/dev/null
  sips -z 512 512   "${ICON_PATH}" --out "${ICONSET_DIR}/icon_512x512.png" >/dev/null
  iconutil -c icns "${ICONSET_DIR}" -o "${APP_BUNDLE}/Contents/Resources/app-icon.icns"
  rm -rf "${ICONSET_DIR}"
fi

cat > "${APP_BUNDLE}/Contents/Info.plist" << EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleName</key>
    <string>Personal RAG System</string>
    <key>CFBundleDisplayName</key>
    <string>Personal RAG System</string>
    <key>CFBundleIdentifier</key>
    <string>com.koolbhushan.personalragsystem</string>
    <key>CFBundleVersion</key>
    <string>${APP_VERSION}</string>
    <key>CFBundleShortVersionString</key>
    <string>${APP_VERSION}</string>
    <key>CFBundleExecutable</key>
    <string>PersonalRAGSystem.Presentation.Desktop</string>
    <key>CFBundleIconFile</key>
    <string>app-icon</string>
    <key>CFBundlePackageType</key>
    <string>APPL</string>
    <key>NSHighResolutionCapable</key>
    <true/>
</dict>
</plist>
EOF

ln -s /Applications "${STAGING_DIR}/Applications"

hdiutil create \
  -volname "Personal RAG System ${APP_VERSION}" \
  -srcfolder "${STAGING_DIR}" \
  -ov \
  -format UDZO \
  "${OUT_DIR}/PersonalRAGSystem-${APP_VERSION}-osx-arm64.dmg"

rm -rf "${STAGING_DIR}"
