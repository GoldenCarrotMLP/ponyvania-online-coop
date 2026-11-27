#!/bin/sh
# Rebuild bin/netplay.dll from src/netplay.c with mingw-w64 gcc (MSYS2). Commit the new DLL afterwards:
# it is part of the build id, so both players must use the same one.
cd "$(dirname "$0")/../.." || exit 1
MINGW_BIN=${MINGW_BIN:-/c/msys64/mingw64/bin}
[ -d "$MINGW_BIN" ] && PATH="$MINGW_BIN:$PATH"
gcc -O2 -shared -static-libgcc -o bin/netplay.dll src/netplay.c -lws2_32 -lgdi32 -Wall && echo "built bin/netplay.dll"
