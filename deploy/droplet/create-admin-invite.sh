#!/usr/bin/env bash
# Prints a one-time link for creating the first site admin account. Does nothing once an admin exists.
# Usage on the droplet: sudo study-grid-admin-invite
set -euo pipefail
cd /opt/study-grid/current/api
sudo -u studygrid env $(grep -v '^#' /etc/study-grid/api.env | xargs) \
    ASPNETCORE_ENVIRONMENT=Production \
    Database__Path=/var/lib/study-grid/study-grid.db \
    ./StudyGrid.Api create-admin-invite
