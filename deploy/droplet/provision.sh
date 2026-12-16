#!/usr/bin/env bash
# One-time (safe to re-run) setup for Eagle Quest on the shared droplet: service user, folders,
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

# Written once, never overwritten. The signing key is generated here and never leaves the droplet.
write_env_files() {
    if [ ! -f "$ENV_DIR/api.env" ]; then
        cat > "$ENV_DIR/api.env" <<'ENV'
Auth__PublicUrl=https://www.jmsgameguides.net
Auth__SigningKey=
Cors__Origins=https://www.jmsgameguides.net
ENV
        sed -i "s/^Auth__SigningKey=$/Auth__SigningKey=$(openssl rand -hex 32)/" "$ENV_DIR/api.env"
    fi
    if [ ! -f "$ENV_DIR/web.env" ]; then
        # Nothing secret here today; kept so settings can be added without editing the unit file.
        echo "# Extra settings for the Next.js server" > "$ENV_DIR/web.env"
    fi
    chown root:"$APP_USER" "$ENV_DIR"/*.env
    chmod 640 "$ENV_DIR"/*.env
}

install_services() {
    install -m 644 "$HERE/study-grid-api.service" /etc/systemd/system/
    install -m 644 "$HERE/study-grid-web.service" /etc/systemd/system/
    install -m 755 "$HERE/create-admin-invite.sh" /usr/local/bin/study-grid-admin-invite
    systemctl daemon-reload
    # Enabled, not started: activate.sh starts them once a release is in place.
    systemctl enable study-grid-api study-grid-web >/dev/null
}

install_nginx_site() {
    local site=/etc/nginx/sites-available/study-grid
    # The site's own logs, apart from the other site on this droplet, with their own 14-day limit.
    # The folder is 755 like /var/log/nginx: nginx's www-data workers must be able to enter it to
    # reopen the logs after a rotation (with 750 they failed with "Permission denied"). The files
    # themselves stay 640 www-data:adm, so only root, www-data and adm can read them.
    install -d -o root -g adm -m 755 /var/log/study-grid
    for f in /var/log/study-grid/access.log /var/log/study-grid/error.log; do
        [ -f "$f" ] && chown www-data:adm "$f" && chmod 640 "$f"
    done
    install -m 644 "$HERE/logrotate-study-grid" /etc/logrotate.d/study-grid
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
echo "Provisioned. First time only, after the first deploy: run 'sudo study-grid-admin-invite' for the site admin link."
