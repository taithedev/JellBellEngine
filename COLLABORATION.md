# Project collaboration (async snapshots)

The website API stores inert JSON snapshots in Neon. It does not run code, open URLs from a snapshot, sync cursors, merge concurrent edits, or message members. Give access by existing username only. Owners manage member roles; editors can save; viewers can read. No database credentials belong in the Hub.

## Setup

1. Run the website accounts migration first. Then apply `migrations/001_collaboration.sql` to the same Neon database using the server/migration role. The migration expects `public.jellbell_accounts(id text PRIMARY KEY, username text UNIQUE)`.
2. Wire these paths to the plain Vercel Node function `api/collaboration.mjs`. Put all three before a frontend catch-all:
   - `/api/collaboration/projects/:id/members` → `/api/collaboration?route=members&id=:id`
   - `/api/collaboration/projects/:id` → `/api/collaboration?route=project&id=:id`
   - `/api/collaboration/projects` → `/api/collaboration?route=projects`
3. The entry point imports the shared server-only `getPool().query(text, values)` and `requireUser(req)`. Follow the existing website account session contract. Paths are not anonymous or authenticated by project IDs.

## Hub calls

Send the existing account session on every call. POST/PUT use `Content-Type: application/json`. Errors have `{ "error": "…" }`.

| Method and path | Input | Success |
| --- | --- | --- |
| GET `/api/collaboration/projects` | None | `{ projects: [{ id, name, role, revision, updatedAt }] }`, up to 200 newest accessible projects |
| POST same | `{ "name": "Room", "snapshot": { "objects": [] } }` | **201**, `{ project, snapshot }`; revision 1 |
| GET `/api/collaboration/projects/:id` | Optional `?revision=2` | `{ project, snapshot, snapshotRevision }`; project revision remains the latest |
| GET same + `?history=1` | None | `{ revisions: [{ revision, authoredAt }] }` newest first |
| PUT project path | `{ "expectedRevision": 2, "snapshot": { "objects": [] } }` | `{ project }` with incremented revision |
| GET project path + `/members` | Owner only | `{ members: [{ username, role }] }` excludes owner |
| PUT project path + `/members` | Owner: `{ "username": "existing_name", "role": "editor" }` | `{ member: { username, role } }` |

Never retry a **409** save blindly. It returns the current `revision`; offer to reload and let the editor compare or preserve local changes. A viewer save is **403**. A non-member gets **404** for a project, including its historical revisions. Unauthenticated calls return **401**. Snapshots are JSON objects capped at 1 MiB, with limits on nesting and field count; keep attachments and executable files outside this API. Each project keeps the latest 20 snapshots.

## Tests

Use Node 22+ and an isolated dev install of `@electric-sql/pglite@0.3.15`; set `PGLITE_ENTRY` to its absolute `dist/index.js` location if installed outside the repo. Run `node --test tests/collaboration.test.mjs`. Tests use an in-memory PostgreSQL engine, not a real Neon database or any live account.
