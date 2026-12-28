#!/usr/bin/env bash
set -eu
exec 3<>/dev/tcp/127.0.0.1/8080
printf 'GET /health HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n' >&3
IFS=' ' read -r -t 4 protocol code remainder <&3
[[ "$protocol" == HTTP/* && "$code" == 200 ]]
