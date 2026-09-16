# Deployment Guide

Deploy Kini on a VPS with Docker Compose behind Traefik.

## Prerequisites

- A VPS with Docker and Docker Compose installed
- A domain pointed at the VPS (A/AAAA records)
- Traefik running as the reverse proxy (TLS termination via Let's Encrypt)

## Architecture

```
Internet → Traefik (TLS, :443) → kini-api (:8080, HTTP)
                                → kini-docs (:80, HTTP)
                                ↓
                           kini-mongo (:27017, internal)
```

Traefik handles TLS and forwards `X-Forwarded-For` / `X-Forwarded-Proto`
headers. The Kini API reads these via `UseForwardedHeaders` so rate limiting
(per-IP) and audit logs see the real client IP.

## Docker Compose (production)

Create `docker-compose.prod.yml` on the VPS:

```yaml
services:
  api:
    image: ghcr.io/<owner>/kini-api:<tag>
    container_name: kini-api
    depends_on:
      mongo:
        condition: service_healthy
    environment:
      ASPNETCORE_ENVIRONMENT: Production
      Mongo__ConnectionString: mongodb://mongo:27017
      Mongo__Database: kini

      # --- WebAuthn (REQUIRED) ---
      WebAuthn__RpId: kini.example.com
      WebAuthn__RpName: Kini
      WebAuthn__Origins__0: https://kini.example.com

      # --- Rate limiting (optional, defaults shown) ---
      # RateLimiting__PermitLimit: 10
      # RateLimiting__WindowSeconds: 60
    labels:
      - traefik.enable=true
      - traefik.http.routers.kini.rule=Host(`kini.example.com`)
      - traefik.http.routers.kini.tls.certresolver=letsencrypt
      - traefik.http.services.kini.loadbalancer.server.port=8080
    networks:
      - traefik
      - internal
    restart: unless-stopped

  docs:
    image: ghcr.io/<owner>/kini-docs:<tag>
    container_name: kini-docs
    labels:
      - traefik.enable=true
      - traefik.http.routers.kini-docs.rule=Host(`kini.example.com`) && PathPrefix(`/docs`)
      - traefik.http.routers.kini-docs.tls.certresolver=letsencrypt
      - traefik.http.services.kini-docs.loadbalancer.server.port=80
    networks:
      - traefik
    restart: unless-stopped

  mongo:
    image: mongo:8
    container_name: kini-mongo
    command: ["--auth"]
    environment:
      MONGO_INITDB_ROOT_USERNAME: kini
      MONGO_INITDB_ROOT_PASSWORD: ${MONGO_PASSWORD}
    volumes:
      - mongo-data:/data/db
    networks:
      - internal
    restart: unless-stopped
    healthcheck:
      test: ["CMD", "mongosh", "-u", "kini", "-p", "${MONGO_PASSWORD}", "--quiet", "--eval", "db.adminCommand('ping').ok"]
      interval: 10s
      timeout: 5s
      retries: 5

volumes:
  mongo-data:

networks:
  traefik:
    external: true
  internal:
```

## Environment variables

Create `.env` next to the compose file:

```env
MONGO_PASSWORD=<generate-a-strong-password>
```

Update the API's `Mongo__ConnectionString` to include credentials:

```
Mongo__ConnectionString=mongodb://kini:<password>@mongo:27017/kini?authSource=admin
```

## Required configuration

| Variable | Purpose | Example |
|---|---|---|
| `WebAuthn__RpId` | FIDO2 Relying Party ID (your domain, no protocol) | `kini.example.com` |
| `WebAuthn__RpName` | Human-readable RP name | `Kini` |
| `WebAuthn__Origins__0` | Allowed WebAuthn origin (full URL with https) | `https://kini.example.com` |
| `Mongo__ConnectionString` | MongoDB connection string | `mongodb://kini:pw@mongo:27017/kini?authSource=admin` |
| `Mongo__Database` | Database name | `kini` |

WebAuthn will silently fail if `RpId` or `Origins` are wrong. The browser
requires the RP ID to match the page's effective domain, and the origin must
be HTTPS (except `localhost`).

## Traefik setup

If Traefik isn't set up yet, create a `traefik` Docker network and a minimal
`docker-compose.traefik.yml`:

```yaml
services:
  traefik:
    image: traefik:v3
    command:
      - --providers.docker=true
      - --providers.docker.exposedByDefault=false
      - --entrypoints.web.address=:80
      - --entrypoints.web.http.redirections.entrypoint.to=websecure
      - --entrypoints.websecure.address=:443
      - --certificatesresolvers.letsencrypt.acme.email=you@example.com
      - --certificatesresolvers.letsencrypt.acme.storage=/letsencrypt/acme.json
      - --certificatesresolvers.letsencrypt.acme.httpchallenge.entrypoint=web
    ports:
      - "80:80"
      - "443:443"
    volumes:
      - /var/run/docker.sock:/var/run/docker.sock:ro
      - letsencrypt:/letsencrypt
    networks:
      - traefik
    restart: unless-stopped

volumes:
  letsencrypt:

networks:
  traefik:
    name: traefik
```

Start Traefik first: `docker compose -f docker-compose.traefik.yml up -d`

## Deploying

```bash
# On the VPS:
docker compose -f docker-compose.prod.yml up -d

# Check health:
curl https://kini.example.com/healthz
# → {"status":"ok"}

# Check key resolution:
curl https://kini.example.com/<username>.keys
```

## Building the images

From the repo root (or use the CI-built images from GHCR):

```bash
docker build -f docker/api.Dockerfile -t kini-api:latest .
docker build -f docker/docs.Dockerfile -t kini-docs:latest .
```

The API Dockerfile is a three-stage build: Node (SPA) → .NET SDK (API) →
Alpine runtime. The final image includes `openssh-client` (for SSH signature
verification) and `gnupg` (for GPG key parsing).

## Backups

MongoDB data lives in the `mongo-data` Docker volume. Set up a cron job:

```bash
# Daily backup at 02:00
0 2 * * * docker exec kini-mongo mongodump \
  -u kini -p "$MONGO_PASSWORD" --authenticationDatabase admin \
  --archive --gzip | gzip > /backups/kini-$(date +\%F).gz
```

## Security notes

- The API serves HTTP only. TLS is Traefik's job. Never expose port 8080
  directly to the internet.
- `UseForwardedHeaders` is configured so the rate limiter and audit log see
  the real client IP (from `X-Forwarded-For`). This only works correctly
  behind a trusted proxy like Traefik.
- CSP headers (`Content-Security-Policy`) are set on every response. After
  vendoring Google Fonts, all resources load from `'self'` except Gravatar
  avatars (`img-src`).
- Bearer tokens are stored in `localStorage`. The CSP blocks cross-origin
  script injection, but XSS via a compromised npm dependency would still
  have access. Keep dependencies updated.
- Recovery codes are SHA-256-hashed; plaintexts are shown once at generation
  and never stored.

## Ports reference

| Service | Internal port | Protocol |
|---|---|---|
| kini-api | 8080 | HTTP |
| kini-docs | 80 | HTTP |
| kini-mongo | 27017 | MongoDB wire protocol |

None of these should be exposed to the internet directly. Traefik fronts
the HTTP services; Mongo stays on the internal network only.
