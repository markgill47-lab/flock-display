#!/bin/sh
# Flock Display launcher.
# Restarts Flock Display when it exits with a non-zero code (a crash or a forced kill).
# Stops when it exits with code 0 (the Escape key).
# Arguments are passed to the first launch only, so a restart always resumes from the checkpoint.
# A restart gets the arguments in the FLOCK_RESTART_ARGS environment variable, which is normally not set.

cd "$(dirname "$0")" || exit 1
chmod +x ./FlockDisplay.x86_64 2>/dev/null

./FlockDisplay.x86_64 "$@"
CODE=$?
while [ "$CODE" -ne 0 ]; do
    echo "$(date) exit code $CODE, restarting" >> run.log
    sleep 5
    # Unquoted on purpose so the variable splits into separate arguments.
    ./FlockDisplay.x86_64 $FLOCK_RESTART_ARGS
    CODE=$?
done
