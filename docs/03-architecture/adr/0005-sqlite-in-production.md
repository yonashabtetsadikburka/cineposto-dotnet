# ADR 0005: Keep SQLite in production, with Azure Files as the store of the file

## Status

Accepted · 2026-12-18. Decides the production database that ADR 0003 left open. Since 2026-12-19 the site runs
on one server (ADR 0006): the database stays SQLite, but the copy through Azure Files is not used.

## Context

The site is published on Azure Container Apps, under a subdomain of the owner behind Cloudflare. The budget is zero:
the owner has the Azure for Students credit (100 €, 12 months) and wants no monthly cost.

The data is small and changes rarely:

- 26 cinemas of one region. The whole database, film images included, is about 16 MB.
- One writer: the Scraper, a scheduled job that runs once or a few times a day.
- One reader: the Api, which may run in more than one copy. The web app reads only the Api (ADR 0004) and keeps its
  answers for a minute.

ADR 0003 records that a SQLite file must not be opened on a network file share such as Azure Files, because file
locking is not reliable there.

## Decision

- **The production database stays a SQLite file**, with the EF Core model and migrations already in use. The Domain
  and the connectors do not change.
- **The copy of record lives on an Azure Files share**, mounted as a folder in the Scraper job and in the Api. The
  share only stores the file: **no process opens the database on the share.**
- **The Scraper** copies the file from the share to its local disk, applies the migrations, runs, and writes the
  whole database into one file (no `-wal` file left beside it). It then copies the file to the share under a
  temporary name and renames it over the previous one, so a reader never sees half a file. The previous file is kept
  on the share as one backup. Only one run happens at a time: the job allows one execution, and a run must end
  before the next one is due.
- **The Api** copies the file from the share to its local disk when it starts, applies the pending migrations to its
  own copy, and reads that copy only. Every few minutes it checks whether the share holds a newer file; if so it
  copies it, prepares it the same way and moves new requests to it. When the share cannot be reached, the Api keeps
  serving the copy it has. Its `/health` stays healthy as long as it has a copy to serve.
- **The Api and the Scraper are released together**, from the same commit, so the Api always knows every migration
  found in the file.
- **Local runs do not change** (ADR 0003): without the setting of the share, the Api and the Scraper use the file in
  the shared Docker volume directly, as today.
- The key of the storage account is a secret: it is kept in Azure Key Vault and given to the Container Apps
  environment, never written in Bicep, workflows or the repository.

## Alternatives considered

| Option | Why not |
|---|---|
| Azure SQL Database, free offer | Free for the life of the subscription, but only 100,000 vCore seconds a month (about 28 hours of one core). The database pauses only when nobody uses it: visitors spread over the day keep it awake, the free amount ends before the end of the month and the database stays paused until the next one. It also needs a new provider package and new migrations. |
| Azure Database for PostgreSQL, Flexible Server (B1MS) | Free for 12 months with Azure for Students, then a monthly cost. New provider package and new migrations. |
| SQLite opened directly on Azure Files | File locking is not reliable on the share (ADR 0003): a reader and the writer could damage the file. |
| SQLite in Blob Storage, through the Azure SDK | Works the same way, but needs two new packages (Azure.Storage.Blobs, Azure.Identity). A mounted share needs none. |
| A document database (Cosmos DB free tier) | A different data model: the Infrastructure project would be written again. |

## Consequences

Positive:

- No monthly cost for the database: the share costs cents for a few MB.
- No new package and no new migrations. The tests of Infrastructure keep testing the production provider.
- The Api can run in more copies, and it keeps answering while the share or the Scraper is down.
- One backup of the previous run is always on the share.

Negative:

- The Api shows what the last run of the Scraper wrote. This is already the case today; a newer file reaches the
  Api within a few minutes.
- The copy, the check for a newer file and the switch are code of our own, in Infrastructure, and need their own tests.
- One writer only. A second writer, such as an admin endpoint that changes data, would need another decision.
- Copying the whole file is fine at a few MB. If the data grows a lot (many regions, hundreds of MB), this decision
  must be looked at again.
