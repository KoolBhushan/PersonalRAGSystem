#!/usr/bin/env bash
set -euo pipefail

APP_VERSION="${1:-1.0.0}"
PUBLISH_DIR="${2:-./publish/osx-arm64}"
OUT_DIR="${3:-./dist}"
STAGING_DIR="./dmg-staging"
APP_BUNDLE="${STAGING_DIR}/PersonalRAGSystem.app"

rm -rf "${STAGING_DIR}"
mkdir -p "${APP_BUNDLE}/Contents/MacOS"
mkdir -p "${APP_BUNDLE}/Contents/Resources"
mkdir -p "${OUT_DIR}"

cp -a "${PUBLISH_DIR}/." "${APP_BUNDLE}/Contents/MacOS/"
chmod +x "${APP_BUNDLE}/Contents/MacOS/PersonalRAGSystem.Presentation.Desktop"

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
  "${OUT_DIR}/PersonalRAGSystem-osx-arm64.dmg"

rm -rf "${STAGING_DIR}"
