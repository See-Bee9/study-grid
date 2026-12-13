#!/usr/bin/env bash
# One-time (safe to re-run) setup for Study Grid on the shared droplet: service user, folders,
# a private Node 22 (no system packages changed), systemd units, the nginx site and HTTPS.
# Leaves the obxbeachbirds site, its user and its units untouched.
set -euo pipefail

APP_USER=studygrid
APP_ROOT=/opt/study-grid
DATA_DIR=/var/lib/study-grid
ENV_DIR=/etc/study-grid
NODE_VERSION=22.23.5
DOMAIN=jmsgameguides.net
HERE="$(cd "$(dirname "$0")" && pwd)"

create_user_and_dirs() {
    id -u "$APP_USER" >/dev/null 2>&1 \
        || useradd --system --home-dir "$DATA_DIR" --shell /usr/sbin/nologin "$APP_USER"
    install -d -o root -g root -m 755 "$APP_ROOT" "$APP_ROOT/releases"
    install -d -o "$APP_USER" -g "$APP_USER" -m 750 "$DATA_DIR"
    install -d -o root -g "$APP_USER" -m 750 "$ENV_DIR"
}

install_node() {
    [ -x "$APP_ROOT/node/bin/node" ] && "$APP_ROOT/node/bin/node" -v | grep -q "v$NODE_VERSION" && return 0
    local tmp; tmp="$(mktemp -d)"
    curl -fsSL "https://nodejs.org/dist/v$NODE_VERSION/node-v$NODE_VERSION-linux-x64.tar.xz" -o "$tmp/node.tar.xz"
    rm -rf "$APP_ROOT/node" && mkdir -p "$APP_ROOT/node"
    tar -xJf "$tmp/node.tar.xz" -C "$APP_ROOT/node" --strip-components=1
    rm -rf "$tmp"
}

# Written once, never overwritten: the Auth0 secrets are added by hand (see README).
write_env_files() {
    if [ ! -f "$ENV_DIR/api.env" ]; then
        cat > "$ENV_DIR/api.env" <<'ENV'
Auth0__Domain=dev-cckukjp5in8bnz8o.us.auth0.com
Auth0__Audience=https://jmsgameguides.net/api
Cors__Origins=https://jmsgameguides.net
Access__AllowedDomains__0=ortn.edu
# Real addresses live only here on the droplet, never in the public repo.
# The first teacher (more can be added on the admin page):
# Access__TeacherEmails__0=
# Personal admin addresses allowed in from outside the school domain:
# Access__AdminEmails__0=
ENV
    fi
    if [ ! -f "$ENV_DIR/web.env" ]; then
        cat > "$ENV_DIR/web.env" <<'ENV'
AUTH0_DOMAIN=dev-cckukjp5in8bnz8o.us.auth0.com
AUTH0_CLIENT_ID=zPMPiZO8LNqXCmi196ev2melODaHkWdb
AUTH0_AUDIENCE=https://jmsgameguides.net/api
# Fill these two in by hand:
AUTH0_CLIENT_SECRET=
AUTH0_SECRET=
ENV
        sed -i "s/^AUTH0_SECRET=$/AUTH0_SECRET=$(openssl rand -hex 32)/" "$ENV_DIR/web.env"
    fi
    chown root:"$APP_USER" "$ENV_DIR"/*.env
    chmod 640 "$ENV_DIR"/*.env
}

install_services() {
    install -m 644 "$HERE/study-grid-api.service" /etc/systemd/system/
    install -m 644 "$HERE/study-grid-web.service" /etc/systemd/system/
    systemctl daemon-reload
    # Enabled, not started: activate.sh starts them once a release is in place.
    systemctl enable study-grid-api study-grid-web >/dev/null
}

install_nginx_site() {
    local site=/etc/nginx/sites-available/study-grid
    if [ -f "/etc/letsencrypt/live/$DOMAIN/fullchain.pem" ]; then
        install -m 644 "$HERE/nginx-jmsgameguides-https.conf" "$site"
    else
        install -m 644 "$HERE/nginx-jmsgameguides.conf" "$site"
    fi
    ln -sfn "$site" /etc/nginx/sites-enabled/study-grid
    nginx -t && systemctl reload nginx
}

# Needs DNS for the domain pointing at this droplet. Skipped (with a note) until it does.
issue_certificate() {
    [ -f "/etc/letsencrypt/live/$DOMAIN/fullchain.pem" ] && return 0
    local ip; ip="$(curl -fsS https://api.ipify.org || true)"
    if [ "$(getent hosts "$DOMAIN" | awk '{print $1}' | head -1)" != "$ip" ]; then
        echo "DNS for $DOMAIN doesn't point at this droplet ($ip) yet; skipping HTTPS. Re-run provision after DNS changes."
        return 0
    fi
    certbot certonly --nginx --non-interactive --agree-tos --register-unsafely-without-email \
        -d "$DOMAIN" -d "www.$DOMAIN" --cert-name "$DOMAIN"
    install_nginx_site
}

create_user_and_dirs
install_node
write_env_files
install_services
install_nginx_site
issue_certificate
echo "Provisioned. Remember to fill AUTH0_CLIENT_SECRET in $ENV_DIR/web.env."
