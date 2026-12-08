#!/bin/bash
# Build the Windows apps from WSL into publish/: ClaudeSessions and Consignes into publish/, Conversations (Avalonia)
# into publish/Conversations/ (its own folder, replaced alone by install.ps1 -ConversationsOnly while the others run).
# Usage: ./publish.sh [--conversations]   (--conversations: publish Conversations alone)
set -euo pipefail
root=$(cd "$(dirname "$0")" && pwd)
conversations_only=false
case "${1:-}" in
  "") ;;
  --conversations) conversations_only=true ;;
  -h|--help) sed -n '2,4p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
  *) echo "publish: unknown option: $1" >&2; exit 2 ;;
esac
# The update from the app runs this through a non-interactive login shell, where ~/.bashrc stops before
# putting a user-installed SDK on PATH.
command -v dotnet > /dev/null || export PATH="${DOTNET_ROOT:-$HOME/.dotnet}:$PATH"
command -v dotnet > /dev/null || { echo "publish: dotnet not found on PATH nor in ${DOTNET_ROOT:-$HOME/.dotnet}" >&2; exit 1; }

# dotnet publish never empties its output folder: a file of an older build would be installed with the new one.
rm -rf "$root/publish/Conversations"
# The former WPF Conversations, published into publish/ itself before it had its own folder, must not be installed again.
rm -f "$root/publish/Conversations".{exe,dll,pdb,xml,deps.json,runtimeconfig.json}
# Conversations is the Avalonia app, in its own folder: its packages never meet those of the WPF apps.
dotnet publish "$root/src/ClaudeSessions.Conversations.Desktop" -c Release -r win-x64 --self-contained false -o "$root/publish/Conversations" -nologo
expected=(Conversations/ConversationsAvalonia.exe)

if [ "$conversations_only" = false ]; then
  "$root/restore-terminal-control.sh"
  for project in ClaudeSessions.Windows ClaudeSessions.Consignes; do
    dotnet publish "$root/src/$project" -c Release -r win-x64 --self-contained false -o "$root/publish" -nologo
  done
  expected+=(ClaudeSessions.exe Consignes.exe Markdig.dll Microsoft.Terminal.Wpf.dll Microsoft.Terminal.Control.dll conpty.dll x64/OpenConsole.exe)
fi

for file in "${expected[@]}"; do
  [ -f "$root/publish/$file" ] || { echo "publish: $file missing from publish/" >&2; exit 1; }
done
echo "Published to $root/publish"
