#!/bin/bash
# Start the checks inside the container. A run that hangs ends after LIMIT seconds.
rm -f /tmp/.X9-lock
# When a program falls over, the debugger of Wine writes down where, and the run ends at once. Its window, which would wait for somebody until LIMIT, is switched off in the image.
Xvfb :9 -screen 0 1600x1000x24 -nolisten tcp >/dev/null 2>&1 &
# On a busy computer the screen needs longer. Without it every window ends with the words "Success.", which look like a fault of the app.
for _ in $(seq 600); do [ -e /tmp/.X11-unix/X9 ] && break; sleep 0.1; done
[ -e /tmp/.X11-unix/X9 ] || { echo "The screen for Wine did not start within a minute."; exit 9; }
timeout "${LIMIT:-280}" wine /app/Checks.exe "$@" 2> >(grep -v 'libEGL\|shader cache' >&2)
code=$?; wineserver -k
[ $code = 0 ] || grep "changed nothing" /dwrite.txt
exit $code
