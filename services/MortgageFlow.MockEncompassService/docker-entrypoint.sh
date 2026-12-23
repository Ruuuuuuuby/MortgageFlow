#!/bin/sh
set -eu
mkdir -p /data
chown -R app:app /data
exec su -s /bin/sh app -c 'exec dotnet MortgageFlow.MockEncompassService.dll'
