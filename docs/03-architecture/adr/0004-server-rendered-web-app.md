# ADR 0004: Draw the pages on the server, in a web app of their own

## Status

Accepted · 2026-12-08. Replaces the part of ADR 0003 that has the Api serve the web frontend.

## Context

The web frontend was one `index.html` served by the Api, with hash addresses (`#/film?id=3`). The redesign of the
interface (mockups in `docs/design/mockup/`) asks for real addresses (`/`, `/film/{slug}`, `/cinema`,
`/cinema/{slug}`), pages that answer with their own title and status code (a real 404), structured data for search
engines, and a site that can grow from Umbria to all of Italy. The owner decided on 2026-12-08: real addresses and
rendering on the server, no hash routing.

`AGENTS.md` (section 2) says that the web layer consumes only the public Api, with no direct database or Connector
access. The requirements left open "Frontend framework: Blazor or React?".

## Decision

- A new project, `src/CinePosto.Web`, draws the pages with ASP.NET Core Razor Pages. It has no package and no project
  reference: it reads the catalog through the Api only (`CINEPOSTO_API_BASE_URL`), with a short cache for the list of
  cinemas.
- The Api serves JSON only. It no longer serves the files of the pages.
- The web app forwards the read-only catalog requests of the scripts (`/api/v1/cinemas`, `films`, `films/{slug}`,
  `showings`) to the Api, so the pages and their data share one origin (no CORS). The admin endpoint is not forwarded.
- Each film gets a slug, stored with it and never changed once given, so a shared link keeps working when a source
  rewrites the title. Two films with the same slug get `-2`, `-3`. The Api gives a film by its slug.
- The texts stay in `web/i18n/it.json` and `en.json`, read by both the server and the scripts, with the same rules
  (placeholders, plural keys, Italian as the fallback).
- Language, theme and city are kept in three cookies for a year, set by a form posted to `/preferenze`, which goes
  back only to a page of this site. The theme also switches without a reload.
- The pages tell search engines not to index them unless `CINEPOSTO_ALLOW_INDEXING` is `true`: The Space and UCI do
  not allow republishing their data (requirements, section 9). A canonical link is written only when
  `CINEPOSTO_PUBLIC_BASE_URL` is set.
- The move is gradual. In the first step the server draws the shell (head, header, footer, title and status of each
  address) and the existing scripts draw the content. Each later step of the redesign moves one page to the server.
- Locally the web app is a second Compose service. It is the only one published for the browser (`WEB_PORT`); the Api
  is published on `127.0.0.1` only (`API_ADMIN_PORT`), for its admin endpoint.

## Alternatives considered

| Option | Why not |
|---|---|
| Keep the hash router and add server routes in the Api | The Api would draw HTML and read the database for it, against `AGENTS.md`; and a page drawn by a script answers 200 for an address that does not exist. |
| Pages in the Api project | One container less, but the same breach of the layering: the Api would be both the data and its presentation. |
| Blazor | Server-side Blazor keeps a connection open per visitor, and WebAssembly ships the runtime to the browser: both are heavy for read-only pages. Razor Pages give plain HTML. |
| React or another JavaScript framework | Needs a Node build and npm dependencies, and server rendering would need a Node server too. The pages are lists and forms, which HTML drawn on the server does well. |

## Consequences

Positive:

- Every page has its own address, title and status code, and works when opened directly, shared or reloaded.
- The web app can be tested end to end with a fake Api, with no database.
- The Api can be kept private in every environment.

Negative:

- Two containers instead of one, locally and on Azure. The web app needs the Api to draw film and cinema pages: when
  the Api does not answer, those pages answer 503.
- Until the last step of the redesign, the content of the pages still needs JavaScript.
- A film that has no showings any more still has a page (its slug stays), so the content script must handle a film it
  cannot find in the catalog of the day.
