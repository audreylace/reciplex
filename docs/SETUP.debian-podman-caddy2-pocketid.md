# Setup on Debian using Podman, Caddy, and PocketId

This guide is for setting up Reciplex on a Debian system. The container
engine that will be used is Podman. PocketId will serve as the OpenID Connect
server. Caddy will provide HTTPS certificate management and termination.

## Setup the base machine

### 1. Install Podman & Prerequisites

Install Podman along with uidmap to facilitate rootless user and group mappings.

```bash
sudo apt-get update
sudo apt-get -y install podman uidmap
```

### 2. Base Host Configurations

Execute these steps to tune the host kernel, systemd network dependencies, and shared storage layers.
Increase Per-User Key Ring Limits: Prevents exhaustion from container lifecycles.

```bash
sudo tee /etc/sysctl.d/99-keys.conf << 'EOF'
kernel.keys.maxkeys = 20000
kernel.keys.maxbytes = 500000
EOF

sudo sysctl -p /etc/sysctl.d/99-keys.conf
```

**Enable Network-Online Target**: Prevents a default 90-second systemd startup delay on Debian.

```bash
sudo systemctl enable systemd-networkd-wait-online.service
```

**Initialize Central Image Repository**: Provides a shared workspace for offline container tarballs.

```bash
sudo mkdir -p /var/lib/shared-container-tarballs
sudo chmod -R 755 /var/lib/shared-container-tarballs
```

**Enable packet forwarding**: nftables will route 80/443 to the podman caddy container

```bash
sudo sysctl -w net.ipv4.ip_forward=1
# To make it permanent:
echo "net.ipv4.ip_forward=1" | sudo tee /etc/sysctl.d/99-forwarding.conf
```

### 3. Verify Basic Host Installation

Run standard images to confirm rootless containerization and fundamental networking function.

```bash
# Verify basic runtime execution
podman run --name hello-world docker.io/hello-world

# Verify rootless port mapping with Nginx; Open the server in your browser
podman run --name basic_httpd -d -p 8080:80/tcp docker.io/nginx

# Cleanup validation containers
podman stop hello-world basic_httpd
podman rm hello-world basic_httpd
podman ps -a
```

### Common Problems

Debian minimal cloud images fails to have the needed packages for a podman ssh session to function properly.

**Symptom:**

```
WARN[0000] The cgroupv2 manager is set to systemd but there is no systemd user session available
WARN[0000] For using systemd, you may need to log in using a user session
WARN[0000] Alternatively, you can enable lingering with: `loginctl enable-linger 1000` (possibly as root)
WARN[0000] Falling back to --cgroup-manager=cgroupfs
```

**Resolution:**
Install needed packages for the ssh session to properly start a systemd session and then reboot the server.

```
sudo apt update && sudo apt install -y libpam-systemd dbus-user-session
sudo loginctl enable-linger $(id -u)
sudo reboot
```

## Infrastructure setup

In production, Reciplex and its support services run inside a unprivileged user account to limit system level
damage in the event of a misbehaving app or security exploitation.

### 1. User & Environment Setup

Isolate the application ecosystem inside a dedicated system user account.

```bash
# Create application service user
sudo useradd -u 2001 -m reciplex
sudo usermod -s /usr/sbin/nologin reciplex

# Configure Sub-UID/GID allocation blocks
sudo usermod --add-subuids 300000-365535 --add-subgids 300000-365535 reciplex

# Enable systemd lingering for boot persistence
sudo loginctl enable-linger reciplex
```

**(Optional) Systemd Resource Allocation Slice**
Note: Execute this step only if deploying on a shared server. Skip for dedicated application VMs.

```bash
sudo mkdir -p /etc/systemd/system/user-2001.slice.d

sudo tee /etc/systemd/system/user-2001.slice.d/99-limits.conf << 'EOF'
[Slice]
CPUQuota=200%
MemoryHigh=1700M
MemoryMax=2048M
MemorySwapMax=2048M
EOF

sudo systemctl daemon-reload
```

### 2. Secret & Configuration Staging

**PocketID API and Client Registration**

Before starting Reciplex, configure PocketID with the Reciplex API resource and two OIDC clients:

1. In PocketID, create an API resource named `Reciplex` with resource identifier
   `https://reciplex-application-domain.example.com` (the Reciplex public origin, without a trailing slash).
   Add these permissions (the keys are the normalized `resource:action` scopes):

   | Key | Name |
   | --- | --- |
   | `api` | Access the website and HTTP API |
   | `mcp` | Access the MCP API |
   | `books:read` | Read books |
   | `books:write` | Write books |
   | `book-access:manage` | Manage book access entries |
   | `trash:read` | Read trash |
   | `trash:restore` | Restore trash |
   | `trash:purge` | Permanently delete trash |
   | `share-requests:read` | Read share requests |
   | `share-requests:write` | Write share requests |
   | `users:read` | Read users |
   | `users:write` | Write users |

2. Create the browser OIDC client named `Reciplex`:
   - Confidential client (`isPublic: false`), PKCE enabled, skip consent enabled for the first-party app.
   - Callback URL: `https://reciplex-application-domain.example.com/api/v1/oidc/sign-in`.
   - Logout callback URL: `https://reciplex-application-domain.example.com/api/v1/oidc/sign-out`.
   - Launch URL: `https://reciplex-application-domain.example.com`.
   - Access token lifetime: 15 minutes (the browser session lifetime is managed by Reciplex).
   - Under API access, add `Reciplex` with **User delegated access** enabled and grant `api` and all
     ten domain permissions. Do not grant `mcp`.
     Leave client access (machine-to-machine) disabled.

   Reciplex requests `openid profile email` plus `api` and all ten domain scopes and sends the API
   resource identifier during login. Put this client's ID and secret into `oidc-secrets.settings.json` below.

3. Create the confidential MCP client named `Reciplex MCP` for delegated MCP access:
   - Confidential client (`isPublic: false`), PKCE enabled, skip consent disabled.
   - No callback URL or launch URL is required for device-code flow; add callback URLs if you use
     authorization-code login instead.
   - Short access token lifetime: 15 minutes. Set the refresh token lifetime to the minimum (1 minute)
     and do not request `offline_access` so delegated clients do not receive refresh tokens.
   - Under API access, add `Reciplex` with **User delegated access** enabled and grant `mcp` and the
     domain permissions the MCP client needs. Do not grant `api` unless the same client must also call the
     website/HTTP API.
     Leave **Client access** disabled: Reciplex endpoints operate on the authenticated user's account and
     do not support client-credentials tokens without a user subject.
   - A separate delegated HTTP API client should be granted `api` and domain permissions, not `mcp`.
   - Distribute this client's ID and secret to MCP clients separately. Reciplex only needs
     `Reciplex:Oidc:Audience` for token validation; it does not store the client secret.

4. Existing browser sessions must sign out and sign in again after rollout so their cookie principal
   contains the `api` and domain scope claims.

Log in or assume the identity of the target deployment user to stage application parameters and sensitive cryptographic materials.

```bash
# Switch to the reciplex context (or perform tasks inside its home scope)
mkdir -p ~/.secret-staging ~/.config/containers/systemd ~/.config/caddy ~/.config/reciplex
chmod 700 ~/.secret-staging
```

**Staging Secret Materials**

To get `ClientId` and `ClientSecret` likely involves setting up Caddy and PocketId first. Once those are setup and confirmed running, add the Reciplex application to PocketId and then populate these values.

```
# 1. PocketID Master Key
openssl rand -base64 32 >> ~/.secret-staging/pocketid.key

# 2. Meilisearch Master Key and Reciplex Search Settings
MEILI_MASTER_KEY=$(openssl rand -base64 32)
printf '%s' "$MEILI_MASTER_KEY" > ~/.secret-staging/meilisearch_master_key
cat << EOF > ~/.secret-staging/search-secrets.settings.json
{
  "Reciplex": {
    "SearchExporter": {
      "AuthenticationToken": "$MEILI_MASTER_KEY"
    }
  }
}
EOF
unset MEILI_MASTER_KEY

# 3. OpenID Connect Secrets Configurations
cat << 'EOF' > ~/.secret-staging/oidc-secrets.settings.json
{
  "Reciplex": {
    "OidcSecrets": {
      "ClientId": "<< open id connect client Id >>",
      "ClientSecret": "<< open id connect client secret >>"
    }
  }
}
EOF

# 4. Data Protection Keypairs
openssl genrsa -out ~/.secret-staging/dp_key.pem 4096
openssl req -new -x509 -key ~/.secret-staging/dp_key.pem -out ~/.secret-staging/dp_cert.pem -days 365 -subj "/CN=ReciplexDataProtectionCert"

# 5. Import files directly into Podman Secret Store
podman secret create pocketidKey ~/.secret-staging/pocketid.key
podman secret create meilisearchMasterKey ~/.secret-staging/meilisearch_master_key
podman secret create reciplexSearchSecretsSettingsJson ~/.secret-staging/search-secrets.settings.json
podman secret create reciplexOidcSecretsSettingsJson ~/.secret-staging/oidc-secrets.settings.json
podman secret create reciplexDpKey ~/.secret-staging/dp_key.pem
podman secret create reciplexDpCert ~/.secret-staging/dp_cert.pem

# 6. Securely purge staging workspace
rm -rf ~/.secret-staging
```

**Reciplex Application Settings (`~/.config/reciplex/appsettings.json`)**

```json
{
  "Urls": "http://0.0.0.0:5000",
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "Microsoft.AspNetCore": "Warning",
      "Microsoft.EntityFrameworkCore": "Warning"
    }
  },
  "AllowedHosts": "*",
  "Reciplex": {
    "Oidc": {
      "Enable": true,
      "Authority": "https://your-pocketid-server.example.com",
      "Audience": "https://reciplex-application-domain.example.com",
      "InsecureDisableHttps": true,
      "BackChannelHostOverride": "http://pocketid:1411"
    },
    "Jwt": {
      "Enable": true
    },
    "Routing": {
      "Domain": "https://reciplex-application-domain.example.com",
      "InsecureTrustProxy": true
    },
    "ShortIds": {
      "MinLength": 16,
      "Alphabet": "<< short id alphabet >>"
    },
    "DataProtection": {
      "KeyStorageDirectory": "/var/opt/reciplex/data-protection",
      "EncryptionCertificate": "/etc/opt/reciplex/data-protection/cert.pem",
      "EncryptionPrivateKey": "/etc/opt/reciplex/data-protection/key.pem"
    },
    "Sqlite": {
      "Enable": true,
      "DatabaseConnection": "Data Source=/var/opt/reciplex/recipe-book.db;Mode=ReadWriteCreate;Cache=Private;",
      "EnableMigrations": true
    },
    "SearchExporter": {
      "Enable": true,
      "Host": "http://meilisearch:7700",
      "IndexPrefix": "",
      "SearchExportBatchSize": 20,
      "SearchDeleteBatchSize": 20
    },
    "RateLimiting": {
      "Enable": true
    },
    "Metrics": {
      "Enable": false,
      "ExportUri": "http://victoriametrics:8428/opentelemetry/v1/metrics",
      "ServiceName": "Reciplex"
    }
  }
}
```

`Reciplex:Oidc:Audience` is the Reciplex API resource identifier. It must match the PocketID API resource
(for example `https://reciplex-application-domain.example.com/api/v1/mcp` when using a path-specific MCP
endpoint) and is sent as the RFC 8707 `resource` during browser sign-in so PocketID can grant the custom
scopes. It is also the expected JWT bearer audience and the `resource` advertised by protected-resource
metadata. `Reciplex:Jwt:Enable` controls whether bearer tokens are accepted. Allowed signing algorithms
default to asymmetric `RS256`/`RS384`/`RS512`, `PS256`/`PS384`/`PS512`, and `ES256`/`ES384`/`ES512`,
with a 30 second clock skew.

`BackChannelHostOverride` is an origin only (`http://pocketid:1411`); the request path is preserved, so userinfo, query, fragment, and paths in the override are rejected at startup. Rewrites apply only to requests whose scheme, host, and port match `Authority`, and the original authority is preserved in the `Host` header.

An HTTPS `Authority` with an HTTP `BackChannelHostOverride` requires `InsecureDisableHttps: true`, as in the example. That flag and `InsecureAcceptAnyServerCertificate` are only for a trusted local/container network, not public providers. Discovery, token, userinfo, and JWKS endpoints must be on the `Authority` origin and must not redirect: automatic redirects are disabled, and cross-origin requests through the override client are rejected.

**Trash Configuration (`Reciplex:Trash`)**

`Reciplex:Trash:Retention` is optional and controls how long trashed recipes and books may be
restored before permanent deletion starts. It accepts a .NET `TimeSpan` value and defaults to 30
days (`30.00:00:00`). Retention is captured when an item is trashed, so changing this setting does
not move existing restore deadlines.

**Search Index Configuration (`Reciplex:SearchExporter`)**

Reciplex uses Meilisearch for recipe and recipe-book search. SQLite remains the source of truth, and background services keep the search index in sync. The `SearchExporter` section in `appsettings.json` accepts these options:

| Key | Default | Description |
| --- | --- | --- |
| `Enable` | `false` | Enables search export and lookup. If `false`, no Meilisearch container or token is needed. Deletion tracker rows remain pending until search is enabled, retention expires, or their deletion attempts are exhausted. |
| `Host` | empty | Base URL of the Meilisearch service as reachable from the Reciplex container. On the shared `reciplex.network`, use `http://meilisearch:7700`. |
| `AuthenticationToken` | empty | Bearer token for Meilisearch. This is stored in `search-secrets.settings.json` rather than `appsettings.json`. Use the Meilisearch master key, or a scoped API key with permission to read/write/delete indexes, documents, and index settings. |
| `IndexPrefix` | empty | Optional prefix prepended verbatim to every index UID (`recipeBooks` by default). Include your own separator, for example `prod-`, when multiple Reciplex instances share one Meilisearch server. |
| `SearchExportBatchSize` | `20` | Maximum number of records exported per batch. Larger batches sync faster but use more RAM on both Reciplex and Meilisearch. |
| `SearchDeleteBatchSize` | `20` | Maximum number of records deleted per batch. Larger batches purge deleted records faster at the cost of more CPU and RAM. |

When enabled, Reciplex creates the `recipeBooks` index (or `<IndexPrefix>recipeBooks`) with primary key `id`, configures the required filterable attributes, and begins exporting recipes and books. If Meilisearch is unreachable, the background services keep retrying, but search requests fail until it recovers. To force a full rebuild after changing the index configuration or recovering stale documents, stop the Reciplex container and run it once with the same configuration arguments plus `--reset-search-export` (rebuilds from SQLite using the existing index) or `--reset-search-index` (drops the remote index first, then rebuilds).

**Rate Limiting Configuration (`Reciplex:RateLimiting`)**

Rate limiting is disabled by default. When enabled, authenticated requests are limited per authenticated OIDC/JWT identity using a sliding window, while unauthenticated requests must pass both a global anonymous token bucket and a per-IP fixed window. Rejected requests receive HTTP `429 Too Many Requests` with the body `Too many requests.` and are not queued. The `RateLimiting` section accepts:

| Key | Default | Description |
| --- | --- | --- |
| `Enable` | `false` | Enables all rate limiters. If `false`, requests bypass rate limiting. |
| `AuthUserWindowSeconds` | `10` | Sliding-window duration in seconds for each authenticated identity. |
| `AuthUserWindowSegments` | `4` | Number of segments in the authenticated sliding window. |
| `AuthUserMaxRequests` | `100` | Maximum requests per authenticated identity during the sliding window. |
| `PerIpMaxRequests` | `200` | Maximum requests per anonymous client IP during the fixed window. |
| `PerIpWindowSeconds` | `60` | Fixed-window duration in seconds for the per-IP anonymous limiter. |
| `GlobalBucketMaxTokens` | `1000` | Maximum token capacity of the global anonymous token bucket. |
| `GlobalBucketReplenishRate` | `20` | Tokens added to the global anonymous token bucket per replenishment period. |
| `GlobalBucketReplenishPeriodSeconds` | `1` | Replenishment period in seconds for the global anonymous token bucket. |

When running behind Caddy, keep `Reciplex:Routing:InsecureTrustProxy` enabled as in the example so forwarded client IP addresses are used for the per-IP limiter. Authenticated identities bypass the anonymous limiters and are keyed by their token issuer and subject, so a single user cannot affect another user's sliding window.

**Metrics Configuration (`Reciplex:Metrics`)**

Reciplex can export metrics using OpenTelemetry over OTLP/HTTP protobuf. Metrics export is disabled by default. The `Metrics` section accepts:

| Key | Default | Description |
| --- | --- | --- |
| `Enable` | `false` | Enables OpenTelemetry metric collection and OTLP export. |
| `ExportUri` | empty | Absolute OTLP/HTTP endpoint URI. Required when `Enable` is `true`; startup fails if it is blank. For VictoriaMetrics on the shared network, use `http://victoriametrics:8428/opentelemetry/v1/metrics`. |
| `ServiceName` | `Reciplex` | Value of the OpenTelemetry `service.name` resource attribute attached to exported metrics. |

When enabled, instrumentation covers ASP.NET Core, .NET runtime, process, HTTP clients, and Entity Framework Core. Application-specific meters are also exported:

- `Reciplex.SearchExporter`: `reciplex.search_exporter.leases.broken`, `reciplex.search_exporter.batches.poisoned`, `reciplex.search_exporter.rows.failed`, `reciplex.search_exporter.task.errors`, and `reciplex.search_exporter.operation.duration`.
- `Reciplex.Database.Deletion`: `reciplex.database.search_deletions.abandoned` and `reciplex.database.task.errors`.

To enable export, add the optional VictoriaMetrics container below (or point `ExportUri` at another OTLP/HTTP metrics endpoint such as VictoriaMetrics, and set `Enable` to `true`).

**Caddy Application Settings (`~/.config/caddy/Caddyfile`)**

```
{
    admin off
    http_port  8080
    https_port 8443
}

your-pocketid-server.example.com{
    reverse_proxy 127.0.0.1:1411
    header Alt-Svc "h3=\":443\"; ma=2592000"
}

reciplex-application-domain.example.com {
    reverse_proxy 127.0.0.1:5000
    header Alt-Svc "h3=\":443\"; ma=2592000"
}
```

### 3. Build Reciplex Image

We need to build Reciplex from source since it is not distributed publicly in any container registry. These steps
assume you are building the image on the host machine under a dedicated user with sudo privileges. The build
creates a tarball that is loaded into a central location. The dedicated user then pulls that tarball back
into their local podman instance and runs it.

```bash
mkdir -p ~/projects
git clone https://github.com/audreylace/reciplex.git
cd reciplex.git

# Compile production image target
COMMIT_HASH=$(git rev-parse --short HEAD)
podman build --build-arg SOURCE_REVISION_ID=$(git rev-parse HEAD) -t reciplex-server:${COMMIT_HASH} .

# Export compilation artifacts to global storage archive
podman save -o /tmp/reciplex-${COMMIT_HASH}.tar localhost/reciplex-server:${COMMIT_HASH}
sudo mv /tmp/reciplex-${COMMIT_HASH}.tar /var/lib/shared-container-tarballs
sudo chown root:root /var/lib/shared-container-tarballs/reciplex-${COMMIT_HASH}.tar
```

In the `reciplex` user pull the image over:

```bash
# Load production artifact into runtime instance space
podman load -i /var/lib/shared-container-tarballs/reciplex-${COMMIT_HASH}.tar
podman tag localhost/reciplex-server:${COMMIT_HASH} localhost/reciplex-server:latest
```

### 4. Quadlet Systemd Unit Manifests

Drop these standard Podman Quadlet configuration definitions into `~/.config/containers/systemd/`.
Systemd will dynamically manage container lifecycles from these files.

**Internal Shared Network (`reciplex.network`)**

```Ini, TOML
[Network]
NetworkName=reciplex
```

**Caddy Container (`caddy.container`)**

```Ini, TOML
[Container]
ContainerName=caddy
Image=docker.io/library/caddy:alpine
Network=host
UserNS=auto:size=2000
PublishPort=8080:8080
PublishPort=8443:8443
Volume=%h/.config/caddy:/etc/caddy:ro
Volume=caddy-volume:/data:U
AutoUpdate=registry

[Service]
Restart=always
CPUQuota=200%
MemoryHigh=768M
MemoryMax=1G
MemorySwapMax=1G

[Install]
WantedBy=default.target
```

**Caddy Volume (`caddy.volume`)**

```Ini, TOML
[Volume]
VolumeName=caddy-volume
Label=Stores Caddy data
```

**PocketID Container (`pocketid.container`)**

```Ini, TOML
[Container]
ContainerName=pocketid
Image=ghcr.io/pocket-id/pocket-id:latest
Network=reciplex.network
Volume=pocketid-volume:/app/data:U
UserNS=auto:size=2000
User=1000:1000
Secret=pocketidKey,target=/etc/opt/pocketid/encryption_key,mode=0440,uid=0,gid=1000
AutoUpdate=registry

PublishPort=127.0.0.1:1411:1411

HealthCmd=/app/pocket-id healthcheck
HealthInterval=1m30s
HealthTimeout=5s
HealthRetries=2
HealthStartPeriod=10s

Environment=APP_URL=https://your-pocketid-server.example.com
Environment=TRUST_PROXY=true
Environment=ENCRYPTION_KEY_FILE=/etc/opt/pocketid/encryption_key

[Service]
Restart=always
CPUQuota=100%
MemoryHigh=180M
MemoryMax=256M
MemorySwapMax=256M

[Install]
WantedBy=default.target
```

**PocketID Volume (`pocketid.volume`)**

```Ini, TOML
[Volume]
VolumeName=pocketid-volume
Label=Stores Pocketid data
```

**Meilisearch Container (`meilisearch.container`)**

Meilisearch is only reachable on the internal `reciplex` network; no host port is published. The master key is injected as `MEILI_MASTER_KEY` from the Podman secret, and `MEILI_ENV=production` requires the master key to be set.

```Ini, TOML
[Container]
ContainerName=meilisearch
Image=docker.io/getmeili/meilisearch:latest
Network=reciplex.network
Volume=meilisearch-volume:/meili_data:U
UserNS=auto:size=2000
Secret=meilisearchMasterKey,type=env,target=MEILI_MASTER_KEY
AutoUpdate=registry

Environment=MEILI_ENV=production
Environment=MEILI_NO_ANALYTICS=true

HealthCmd=curl -fsS http://127.0.0.1:7700/health
HealthInterval=1m30s
HealthTimeout=5s
HealthRetries=2
HealthStartPeriod=10s

[Service]
Restart=always
CPUQuota=200%
MemoryHigh=512M
MemoryMax=768M
MemorySwapMax=768M

[Install]
WantedBy=default.target
```

**Meilisearch Volume (`meilisearch.volume`)**

```Ini, TOML
[Volume]
VolumeName=meilisearch-volume
Label=Stores Meilisearch data
```

**VictoriaMetrics Container (`victoriametrics.container`, optional)**

Required only when `Reciplex:Metrics:Enable` is `true`. It receives OTLP metrics from Reciplex on the internal `reciplex` network. The loopback port is published so the metrics can be queried from the host if needed.

```Ini, TOML
[Container]
ContainerName=victoriametrics
Image=docker.io/victoriametrics/victoria-metrics:latest
Network=reciplex.network
Volume=victoriametrics-volume:/storage-data:U
UserNS=auto:size=2000
AutoUpdate=registry

Exec=--storageDataPath=/storage-data --httpListenAddr=:8428
PublishPort=127.0.0.1:8428:8428

[Service]
Restart=always
CPUQuota=100%
MemoryHigh=180M
MemoryMax=256M
MemorySwapMax=256M

[Install]
WantedBy=default.target
```

**VictoriaMetrics Volume (`victoriametrics.volume`, optional)**

```Ini, TOML
[Volume]
VolumeName=victoriametrics-volume
Label=Stores VictoriaMetrics data
```

**Reciplex Container (`reciplex.container`)**

```Ini, TOML
[Container]
ContainerName=reciplex
Image=reciplex-server:latest
Network=reciplex.network
Volume=reciplex-volume:/var/opt/reciplex:U
UserNS=auto:size=2000
User=1654:1654
AutoUpdate=local

Volume=%h/.config/reciplex/appsettings.json:/etc/opt/reciplex/appsettings.json:ro
Secret=reciplexOidcSecretsSettingsJson,target=/etc/opt/reciplex/oidc-secrets.settings.json,mode=0440,uid=0,gid=1654
Secret=reciplexSearchSecretsSettingsJson,target=/etc/opt/reciplex/search-secrets.settings.json,mode=0440,uid=0,gid=1654
Secret=reciplexDpKey,target=/etc/opt/reciplex/data-protection/key.pem,mode=0440,uid=0,gid=1654
Secret=reciplexDpCert,target=/etc/opt/reciplex/data-protection/cert.pem,mode=0440,uid=0,gid=1654

Exec=-R -C /etc/opt/reciplex/appsettings.json -C /etc/opt/reciplex/oidc-secrets.settings.json -C /etc/opt/reciplex/search-secrets.settings.json

PublishPort=127.0.0.1:5000:5000

[Service]
Restart=always
CPUQuota=200%
MemoryHigh=420M
MemoryMax=512M
MemorySwapMax=512M

[Install]
WantedBy=default.target
```

**Reciplex Volume (`reciplex.volume`)**

```Ini, TOML
[Volume]
VolumeName=reciplex-volume
Label=Stores Reciplex data
```

### 5. Start containers

```bash
# Only invoke if systemctl fails saying it can't find dbus socket
export XDG_RUNTIME_DIR=/run/user/$(id -u)

# pull in config
systemctl --user daemon-reload

# Start the cluster units (add victoriametrics if Metrics.Enable is true)
systemctl --user start caddy pocketid meilisearch reciplex
```

### 5. Configure nftables

Use nftables to map low ports `80` and `443` to caddy ports at `8080` and `8443`. Put at `/etc/nftables.conf`.

```
#!/usr/sbin/nft -f

flush ruleset

table inet filter {
	chain input {
		type filter hook input priority filter;
	}
	chain forward {
		type filter hook forward priority filter;
	}
	chain output {
		type filter hook output priority filter;
	}
}

# Create the NAT table if it doesn't exist
table ip nat {
    # Forward external traffic hitting ports 80/443 to Caddy
    chain prerouting {
        type nat hook prerouting priority dstnat; policy accept;
        tcp dport 80 redirect to :8080
        tcp dport 443 redirect to :8443
        # Redirect HTTP/3 / QUIC (UDP 443 -> 8443)
        udp dport 443 redirect to :8443
    }

    # Forward local host traffic (localhost) hitting ports 80/443 to Caddy
    chain output {
        type nat hook output priority dstnat; policy accept;
        oifname "lo" tcp dport 80 redirect to :8080
        oifname "lo" tcp dport 443 redirect to :8443
    }
}
```

Enable the service at boot:

```
# Enable at boot
sudo systemctl enable nftables.service
# Apply now
sudo systemctl start nftables.service
```
