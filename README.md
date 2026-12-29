# Reciplex

Reciplex is a self-hosted web application for organizing and viewing recipes formatted with Markdown.
It features a modern frontend built with React and Material UI (`@mui`), backed by a lightweight,
ASP.NET core service utilizing SQLite3. It also includes a built-in
[Model Context Protocol](https://modelcontextprotocol.io) (MCP) server so MCP-capable clients can
discover and manage your recipe books and recipes.

> ⚠️ **Status:** Reciplex is currently a work in progress (Alpha quality).

## Prerequisites & Installation

Reciplex is designed to run in lightweight, rootless container environments and has been fully tested using
[Podman](https://podman.io).

Because Reciplex does not currently distribute pre-built container images, you will need to build
the image locally from the repository root.

### Build the Container Image

To build the image and tag it automatically using the short Git hash of your current branch checkout, run:

```bash
podman build \
  --build-arg SOURCE_REVISION_ID=$(git rev-parse HEAD) \
  -t reciplex-server:$(git rev-parse --short HEAD) .
```

For easier local deployment, tag this freshly built image as `latest`:

```bash
podman tag localhost/reciplex-server:$(git rev-parse --short HEAD) localhost/reciplex-server:latest
```

#### Cross-building for x86_64 and ARM64

The Dockerfile compiles the frontend and backend on the build host's native
platform and cross-publishes the .NET server for the target platform, so no
emulation is needed.

**Docker**

To build both the `linux/amd64` and `linux/arm64` images:

```bash
./build-container.sh
```

This creates `reciplex-server:<hash>-amd64` and
`reciplex-server:<hash>-arm64`. Run the ARM64 image locally with:

```bash
docker run --rm -p 5000:5000 \
  -v ~/.config/reciplex/appsettings.json:/etc/opt/reciplex/appsettings.json:ro \
  -v reciplex-data:/var/opt/reciplex \
  reciplex-server:$(git rev-parse --short HEAD)-arm64 \
  -R -C /etc/opt/reciplex/appsettings.json
```

To export the AMD64 image as a tarball:

```bash
docker save reciplex-server:$(git rev-parse --short HEAD)-amd64 -o reciplex-server-amd64.tar
```

Load it on another host with:

```bash
docker load -i reciplex-server-amd64.tar
```

To build a single platform manually, use
`docker buildx build --platform linux/amd64 --build-arg SOURCE_REVISION_ID=$(git rev-parse HEAD) --tag reciplex-server:custom --load .`
(or `linux/arm64`).

**Podman**

Podman can build each platform directly when `--platform` is supported by the
installed Buildah version (otherwise build on a host matching the target
architecture or configure QEMU/binfmt for foreign architectures):

```bash
TAG=$(git rev-parse --short HEAD)
REVISION_ID=$(git rev-parse HEAD)
podman build --platform linux/amd64 --build-arg SOURCE_REVISION_ID=${REVISION_ID} -t localhost/reciplex-server:${TAG}-amd64 .
podman build --platform linux/arm64 --build-arg SOURCE_REVISION_ID=${REVISION_ID} -t localhost/reciplex-server:${TAG}-arm64 .
```

Run the ARM64 image locally with:

```bash
podman run --rm -p 5000:5000 \
  -v ~/.config/reciplex/appsettings.json:/etc/opt/reciplex/appsettings.json:ro \
  -v reciplex-data:/var/opt/reciplex \
  localhost/reciplex-server:${TAG}-arm64 \
  -R -C /etc/opt/reciplex/appsettings.json
```

Export the AMD64 image and load it on another host with:

```bash
podman save -o reciplex-server-amd64.tar localhost/reciplex-server:${TAG}-amd64
podman load -i reciplex-server-amd64.tar
```

Tarballs saved by `docker save` can also be loaded with `podman load`, and
tarballs saved by `podman save` can be loaded with `docker load`.

### Configuration

Reciplex relies on an external OpenID Connect (OIDC) identity server (such as Authelia, Keycloak, or PocketID)
to handle user authentication.

Create a configuration file on your host machine at `~/.config/reciplex/appsettings.json`
and paste the following boilerplate:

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
      "Authority": "https://your-oidc-server.example.com",
      "Audience": "https://your-reciplex-domain.example.com"
    },
    "OidcSecrets": {
      "ClientId": "your-oidc-client-id",
      "ClientSecret": "your-oidc-client-secret"
    },
    "Jwt": {
      "Enable": true
    },
    "Routing": {
      "Domain": "https://your-reciplex-domain.example.com"
    },
    "Sqlite": {
      "Enable": true,
      "DatabaseConnection": "Data Source=/var/opt/reciplex/recipe-book.db;Mode=ReadWriteCreate;Cache=Private;",
      "EnableMigrations": true
    }
  }
}
```

### Identity Provider Configuration

Reciplex requires scoped authentication for both browser cookie sessions and optional JWT bearer access. Configure your OIDC provider with the resource scopes `api` and `mcp`, plus the normalized domain scopes `books:read`, `books:write`, `book-access:manage`, `share-requests:read`, `share-requests:write`, `users:read`, and `users:write`.

- Register the browser client for the authorization code flow with PKCE, callback `https://your-reciplex-domain.example.com/api/v1/oidc/sign-in`, logout callback `https://your-reciplex-domain.example.com/api/v1/oidc/sign-out`, launch URL `https://your-reciplex-domain.example.com`, and standard login scopes `openid profile email` plus `api` and all seven domain scopes (not `mcp`). Grant the browser client user-delegated access to the Reciplex API resource with those same permissions.
- Create a confidential MCP client for delegated MCP access to a Reciplex API resource whose resource identifier equals `Reciplex:Oidc:Audience` (for example the public origin `https://your-reciplex-domain.example.com`, or a path-specific MCP endpoint such as `https://your-reciplex-domain.example.com/api/v1/mcp`). Grant user-delegated access to `mcp` and the domain permissions it needs (not `api`), keep client-credentials/machine access disabled, use short-lived access tokens (for example 15 minutes), and do not request `offline_access` or issue refresh tokens.
- For a separate delegated HTTP API client, grant `api` and the needed domain permissions, and do not grant `mcp`. A client granted both `api` and `mcp` intentionally has access to both surfaces.
- `Reciplex:Jwt` defaults to asymmetric `RS256`/`RS384`/`RS512`, `PS256`/`PS384`/`PS512`, and `ES256`/`ES384`/`ES512` tokens with a 30 second clock skew; override `AllowedAlgorithms` or `ClockSkewSeconds` if needed.
- Existing browser cookie sessions must sign out and sign in again after rollout so their cookie principal includes the `api` and domain scope claims.

See `docs/SETUP.debian-podman-caddy2-pocketid.md` for the full deployment steps.

### Running the Application

Once your configuration is saved and your image is built,
spin up the container using the following single command.
This handles data persistence for your recipes and binds the
required configuration file safely into the container.

```bash
podman run -d \
  --name reciplex \
  -p 5000:5000 \
  -v ~/.config/reciplex/appsettings.json:/etc/opt/reciplex/appsettings.json:ro \
  -v reciplex-data:/var/opt/reciplex:Z \
  localhost/reciplex-server:latest \
  -R -C /etc/opt/reciplex/appsettings.json
```

- `-d`: Runs the container detached in the background.
- `-p 5000:5000`: Maps port 5000 of your host to port 5000 inside the container. Access the web UI at http://localhost:5000.
- `-v .../appsettings.json:...:ro`: Mounts your host configuration file into the container as Read-Only (`:ro`) for security
- `-v reciplex-data:/var/opt/reciplex:Z`: Creates a persistent named volume to save your SQLite database. The `:Z` flag ensures correct SELinux permissions if running on distributions like Fedora, RHEL, or Rocky Linux.
- `-R -C ...`: Commands passed directly to the ASP.NET engine telling it to reset the default lookup pathways and prioritize your mounted configuration file.

## MCP Server

Reciplex exposes a stateless [Model Context Protocol](https://modelcontextprotocol.io) server over
Streamable HTTP at:

```
https://your-reciplex-domain.example.com/api/v1/mcp
```

The MCP endpoint authenticates requests with a JWT bearer token issued by your configured OIDC
provider. Tokens must include the `mcp` scope, a user subject, and the permission scopes needed for the
tools being called (for example `books:read` or `books:write`). Browser cookies are not accepted on
the MCP endpoint, and client-credentials/machine tokens without a user subject are not supported.
Set `Reciplex:Jwt:Enable` to `true` and configure a confidential MCP client as described in
[Identity Provider Configuration](#identity-provider-configuration). OAuth protected-resource metadata
is available at `/.well-known/oauth-protected-resource`.

To keep tool discovery focused, the MCP server exposes a gateway of four tools at the top level and
only lists or invokes workflow tools that the caller's scopes permit:

- `search_tools`: searches permitted workflow tools by query and category, or returns a category overview.
- `list_tools`: lists permitted workflow tools with pagination.
- `get_tool`: loads one permitted workflow tool's full descriptor and input schema.
- `invoke_tool`: invokes a permitted workflow tool with the supplied arguments.

Workflow tools are grouped into the `accounts`, `books`, `recipes`, `discovery`, and `sharing`
categories, covering local account management, recipe books and recipes, share links, book access
requests, and library search. The `get_recipe_authoring_guide` tool returns the Markdown authoring
guide, including ingredient and tool expression syntax, before creating or updating recipes.

## Running Tests & Checks

The `Dockerfile.ci` image runs the C# unit tests, ESLint, and Prettier, and writes
TRX and HTML test results, Cobertura XML and HTML coverage reports, an HTML ESLint report, and
lint/format logs to `/reports`.

**Docker**

```bash
docker build -f Dockerfile.ci -t reciplex-ci .
docker run --rm -v "$PWD/reports:/reports" reciplex-ci
```

**Podman**

```bash
podman build -f Dockerfile.ci -t localhost/reciplex-ci .
podman run --rm -v "$PWD/reports:/reports:Z" localhost/reciplex-ci
```

Reports are written to the local `reports/` directory, which is ignored by Git.

## Support and License

Reciplex is licensed under the permissive Apache 2.0 License. It
comes with absolutely no warranty or official support, and is provided strictly "as is."

Users of this application assume all responsibility, maintenance, and labor that running it entails.

## Contributing

See [CONTRIBUTING.md](./CONTRIBUTING.md) for how to contribute to this project.

## AI Usage

I have used AI assistance since the start of this project. Early ideas and design discussions were
iterated on using Gemini's web chat, and development now uses OpenCode for more agentic coding.
I still review, test, and edit all code before it is committed; this project is not "vibe coded."
