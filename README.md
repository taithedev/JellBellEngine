# JellBell Asset Store and Team Workspace

This is the `Website` branch of JellBell Engine. It hosts the public catalog, authenticated asset publishing, and versioned team scene snapshots. Use the native app from the `main` branch to run and edit games.

The Vercel Project is an **Other** project with the static site in `public/` and Node functions in `api/`. Use Node 24 and `npm ci`. No secrets belong in this branch.

Provision a dedicated Neon database branch, managed Better Auth, and a private S3-compatible bucket. Apply the migrations in this order: `migrations/000_accounts.sql`, `sql/store.sql`, `migrations/001_collaboration.sql`. See [STORE.md](STORE.md) and [COLLABORATION.md](COLLABORATION.md) for API contracts.

Server-only configuration: `DATABASE_URL`, `NEON_AUTH_BASE_URL`, `JELLBELL_ORIGIN` (the exact HTTPS public website origin), `STORE_S3_ENDPOINT`, `STORE_S3_REGION`, `STORE_S3_BUCKET`, `STORE_S3_ACCESS_KEY_ID`, and `STORE_S3_SECRET_ACCESS_KEY`. Add the exact public website origin to the Neon Auth trusted domains. Serve credentials only through Vercel encrypted environment settings.

For the first release, each upload is a validated non-executable ZIP up to 3 MiB. Collaboration stores versioned JSON scenes, not files, and does not include live editing or merges. Use the Hub to download verified packages.
