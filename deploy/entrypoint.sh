#!/bin/sh
# Starts the OnCue server as the non-root "app" user. Some hosts (Fly.io) mount the /data volume owned by root,
# so when the container starts as root it first hands /data to "app", then drops privileges.
set -e
if [ "$(id -u)" = "0" ]; then
  chown -R app:app /data
  export HOME=/home/app
  exec setpriv --reuid=app --regid=app --init-groups dotnet /app/OnCue.Web.dll "$@"
fi
exec dotnet /app/OnCue.Web.dll "$@"
