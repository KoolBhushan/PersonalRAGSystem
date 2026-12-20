#!/usr/bin/env bash
set -euo pipefail

APP_VERSION="${1:-1.0.0}"
PUBLISH_DIR="${2:-./publish/linux-x64}"
OUT_DIR="${3:-./dist}"
ICON_PATH="${4:-./src/PersonalRAGSystem.Presentation.Desktop/Assets/app-icon.png}"
PKG_ROOT="./pkg-deb"

rm -rf "${PKG_ROOT}"
mkdir -p "${PKG_ROOT}/DEBIAN"
mkdir -p "${PKG_ROOT}/opt/personalragsystem"
mkdir -p "${PKG_ROOT}/usr/bin"
mkdir -p "${PKG_ROOT}/usr/share/applications"
mkdir -p "${PKG_ROOT}/usr/share/icons/hicolor/512x512/apps"
mkdir -p "${OUT_DIR}"

cp -a "${PUBLISH_DIR}/." "${PKG_ROOT}/opt/personalragsystem/"
chmod +x "${PKG_ROOT}/opt/personalragsystem/PersonalRAGSystem.Presentation.Desktop"

if [ -f "${ICON_PATH}" ]; then
  cp "${ICON_PATH}" "${PKG_ROOT}/usr/share/icons/hicolor/512x512/apps/personalragsystem.png"
  chmod 0644 "${PKG_ROOT}/usr/share/icons/hicolor/512x512/apps/personalragsystem.png"
fi

cat > "${PKG_ROOT}/usr/bin/personalragsystem" << 'EOF'
#!/usr/bin/env bash
exec /opt/personalragsystem/PersonalRAGSystem.Presentation.Desktop "$@"
EOF
chmod 0755 "${PKG_ROOT}/usr/bin/personalragsystem"

cat > "${PKG_ROOT}/usr/share/applications/personalragsystem.desktop" << EOF
[Desktop Entry]
Name=Personal RAG System
Comment=Cross-Platform Local RAG Knowledge Assistant
Exec=/usr/bin/personalragsystem
Icon=personalragsystem
Terminal=false
Type=Application
Categories=Office;Utility;Development;
EOF
chmod 0644 "${PKG_ROOT}/usr/share/applications/personalragsystem.desktop"

cat > "${PKG_ROOT}/DEBIAN/control" << EOF
Package: personalragsystem
Version: ${APP_VERSION}
Section: utils
Priority: optional
Architecture: amd64
Maintainer: KoolBhushan
Description: Personal RAG System cross-platform desktop application
 A .NET 10 + Avalonia UI Retrieval-Augmented Generation (RAG) desktop app
 supporting PDF, DOCX, Markdown, TXT, and JSON ingestion with citations.
EOF

dpkg-deb --build "${PKG_ROOT}" "${OUT_DIR}/PersonalRAGSystem-${APP_VERSION}-linux-x64.deb"
rm -rf "${PKG_ROOT}"
