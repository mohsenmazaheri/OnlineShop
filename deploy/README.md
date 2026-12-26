# Deploying a shop

Each shop is one copy of the stack in `docker-compose.yml`: PostgreSQL 18, the API and the web app.
The same two images serve every shop; everything shop-specific lives in `deploy/.env`. Works on Linux and Windows
hosts with Docker. A step-by-step guide for operators (also without Docker, monitoring, email delivery):
[docs/sysadmin-guide](../docs/sysadmin-guide/en.md) ([فارسی](../docs/sysadmin-guide/fa.md)).

## First start

```bash
cp deploy/.env.example deploy/.env      # fill in every value; keep this file private
docker compose -f deploy/docker-compose.yml --env-file deploy/.env up -d --build
```

- The API applies database migrations and creates the roles and the first admin account on start.
- Only the web container is published (`WEB_PORT`, default 3000), on 127.0.0.1 (`WEB_BIND`). Put a TLS reverse proxy
  in front of it; `nginx.conf` is an example (one canonical host, HTTP → HTTPS). Container logs are rotated (5 × 10 MB).
- Health: `docker compose ps` (web has a healthcheck); the API answers `/health/live` and `/health/ready` inside the network.

## Test vs production instances

| Setting | Test / staging | Production |
|---|---|---|
| `SEO_ALLOW_INDEXING` | `false` (noindex, robots `Disallow: /`) | `true` |
| `SITE_URL` | may be `http://` | `https://…` (enables HSTS) |

## Backups

The `backup` service makes a backup set every day at `BACKUP_TIME` (UTC, default 01:30), and at start when the last
good one is more than a day old. A set is a folder in `BACKUP_DIR` (default `deploy/backups/`):

| File | Holds |
|---|---|
| `database.dump` | the whole database (`pg_dump` custom format; Data Protection keys too, so sign-ins and signed links survive) |
| `media.tar.gz` | the uploaded images and videos |
| `manifest.txt` | last migration, number of tables and media files; for a pre-update set the images that were running |
| `SHA256SUMS` | checksums of the two files |

- **Every set is proven before it is kept** (the restore drill): it is restored into a scratch database
  `<db>_verify`, compared with the manifest, and the scratch database is dropped. A set that fails is not kept.
- Sets older than `BACKUP_KEEP_DAYS` (default 14) are removed; the newest three always stay.
- `docker compose ps` shows the backup container **unhealthy** when the last good backup is more than 26 hours old;
  `docker compose logs backup` says why.
- **Copy the folder off the server** (rsync, rclone, the host's backup tool). Sets contain personal data: keep the
  copies private and encrypted. The sets are readable by root only. Keep `deploy/.env` safe separately: it is
  not in the sets.
- More commands (from the repository root; `-p` / `--env-file` as for the shop):

```bash
docker compose -f deploy/docker-compose.yml --env-file deploy/.env run --rm backup sh /scripts/backup.sh manual
docker compose -f deploy/docker-compose.yml --env-file deploy/.env run --rm backup sh /scripts/verify.sh <set>
bash deploy/restore.sh --list
```

## Updates

```bash
bash deploy/update.sh                          # deploy/.env: pull REGISTRY/IMAGE_TAG
bash deploy/update.sh --build                  # build from this checkout (after git pull)
bash deploy/update.sh shops/a.env shops/b.env  # several shops, one after the other
```

For each shop: a verified backup set `…-pre-update` (with the running images), then the new images, `up -d` (the
API applies its migrations on start), then a wait until the API answers `/health/ready` (`UPDATE_WAIT_SECONDS`,
default 300). A failure stops the run, leaves the other shops alone and prints the command that puts the shop back.
For a newer version set `IMAGE_TAG` in the env file first. Several shops on one host need their own
`COMPOSE_PROJECT_NAME`, `WEB_PORT` and `BACKUP_DIR` in their env files.

## Restoring

```bash
bash deploy/restore.sh --list
bash deploy/restore.sh [--env-file deploy/.env] 20261217-013000-scheduled
```

It asks for the set name again, stops the API and web, replaces the database and media, and starts the shop. For a
`…-pre-update` set it also starts the images that ran before that update (the new code may not run on the old
database); the next `update.sh` pulls the new ones again. To move a shop to a new server: copy `deploy/.env` and a
set into `BACKUP_DIR`, start the stack, then restore the set.

The scripts need bash and Docker Compose (Linux; on Windows Git Bash or WSL). The plain `docker compose` commands
above work in any shell.

## SQL Server or MySQL instead of PostgreSQL (optional)

The same image runs on SQL Server 2019 or later (an existing server; the stack bundles only PostgreSQL). Create an
empty database and a login that owns it, then give the API the provider and its connection string, e.g. in
`deploy/docker-compose.override.yml` next to the compose file:

```yaml
services:
  api:
    environment:
      Database__Provider: SqlServer
      ConnectionStrings__Default: Server=sql.example.com;Database=onlineshop;User Id=onlineshop;Password=...;Encrypt=true
```

```bash
# With -f, Compose reads an override file only when it is named too.
docker compose -f deploy/docker-compose.yml -f deploy/docker-compose.override.yml --env-file deploy/.env up -d
```

- The API applies its SQL Server migrations on start, as with PostgreSQL. Text columns compare exactly
  (`Latin1_General_100_BIN2`), as PostgreSQL does.
- Searching uses a simpler database search on SQL Server: "did you mean" works, but a misspelt word finds nothing.
  For typo-tolerant results and large catalogues, add OpenSearch or Elasticsearch (below).
- The bundled `db` container is then unused; it still starts, because the stack requires `POSTGRES_PASSWORD`.
- The `backup` service is PostgreSQL only: back up the SQL Server database with the server's own tools, together with
  the `media` volume.

MySQL 8.4 or later (9.7 LTS is tested) works the same way with `Database__Provider: MySql` and
`ConnectionStrings__Default: Server=mysql.example.com;Database=onlineshop;User ID=onlineshop;Password=...;SslMode=Required`.
Create the database with `CHARACTER SET utf8mb4 COLLATE utf8mb4_bin`; the API applies its MySQL migrations on start.

- Text compares exactly (`utf8mb4_bin`), as in PostgreSQL. MySQL has no filtered indexes: a "unique unless deleted"
  rule uses a generated column per index (`unique_key_*`), which holds the value only while the row counts.
- Search, the unused `db` container and backups (`mysqldump --single-transaction`) are as for SQL Server above.

## Search engine (optional)

PostgreSQL full-text search is the default and is enough for a few thousand products. For a large catalogue:

```bash
# deploy/.env: SEARCH_PROVIDER=OpenSearch (the bundled container is http://search:9200)
docker compose -f deploy/docker-compose.yml --env-file deploy/.env --profile search up -d
```

- The engine only holds a copy: the API fills it from PostgreSQL in the background (one index per language) and the
  admin's "rebuild index" (SEO page) rebuilds it into new indexes and switches over without downtime. Prices and
  stock are always read from PostgreSQL.
- When the engine is down, slow or more than five minutes behind, the database answers searches and a warning is
  logged; nothing else is affected. The search-data volume can be deleted at any time and is rebuilt on start.
- An existing cluster works too: `SEARCH_PROVIDER=Elasticsearch` (or OpenSearch), `SEARCH_ENGINE_URL` and its
  credentials (`SEARCH_ENGINE_USERNAME`/`PASSWORD` or an Elasticsearch `SEARCH_ENGINE_API_KEY`). Give every shop its
  own `SEARCH_INDEX_PREFIX`. Elasticsearch's licence (Elastic License / SSPL / AGPL) is the operator's responsibility.
- Never publish the bundled engine's port: its security plugin is off because only the API can reach it.

## AI assistant (optional)

The assistant answers from the shop's own data with an open model that [Ollama](https://github.com/ollama/ollama) (MIT) runs on this server.
Default model: Qwen3.5 4B (Apache 2.0, a download of about 3.3 GB).

```bash
# deploy/.env: ASSISTANT_PROVIDER=Ollama
docker compose -f deploy/docker-compose.yml --env-file deploy/.env --profile assistant up -d            # processor only
docker compose -f deploy/docker-compose.yml --env-file deploy/.env --profile assistant-gpu up -d        # NVIDIA card (NVIDIA Container Toolkit on the host)
docker compose -f deploy/docker-compose.yml --env-file deploy/.env exec ollama ollama pull qwen3.5:4b   # once; the GPU service is called ollama-gpu
```

- Give the profile with every later `up` too (or set `COMPOSE_PROFILES=assistant` in `deploy/.env`; `update.sh` then starts it as well).
- Plan about 5 GB of memory on top of the shop's own. Measured with the default model: with an NVIDIA RTX 3050 laptop card (4 GB of its memory used) an answer takes 2 to 5 seconds; without a card, on an 8-core Core i5 laptop, about 20 to 45 seconds (estimated from its reading and writing speed). A card is strongly recommended. Loading the model takes up to a minute after a start, then it stays in memory.
- The model server has no password, so its port is never published. A machine of its own works too: `ASSISTANT_URL=http://10.0.0.5:11434`,
  reachable only on the private network.
- Without internet on the server (or in Iran): pull the model on another computer and copy its `models` folder into the `ollama` volume
  (`/root/.ollama/models`); the image comes through `OLLAMA_IMAGE` like the others.
- The model is not in the backup sets: download it again on a new server.
- Another model: `ASSISTANT_MODEL`; it must be able to use tools and know the shop's languages. Read its licence, and try the questions of
  your customers before you offer it.

## Images and Iran

Releases are published to GitHub Container Registry as `ghcr.io/mohsenmazaheri/onlineshop-api` and `onlineshop-web`,
tagged with the version (`1.0.0`), its minor line (`1.0`) and `latest` (the newest release). Every push to `main` is
published as `main`, for testing only. Pin `IMAGE_TAG` to a version and raise it to update; what changed and what an
operator must do is in [CHANGELOG.md](../CHANGELOG.md), how releases are made in [docs/RELEASING.md](../docs/RELEASING.md).

Docker Hub and some registries are restricted from Iran: for an Iran-hosted shop, mirror the images to a registry that
is reachable there (keeping the names `onlineshop-api` and `onlineshop-web`) and set `REGISTRY` to it, instead of building
on the server. The same goes for PostgreSQL (`POSTGRES_IMAGE`) and the optional search engine (`SEARCH_IMAGE`); Elastic
blocks downloads from Iran, so use OpenSearch there.
