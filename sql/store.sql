BEGIN;
CREATE TABLE IF NOT EXISTS jellbell_store_assets (
 id uuid PRIMARY KEY, slug text UNIQUE NOT NULL CHECK(slug ~ '^[a-z0-9][a-z0-9-]{2,59}$'),
 owner_id text NOT NULL,
 title text NOT NULL CHECK(length(title) BETWEEN 3 AND 80),
 description text NOT NULL CHECK(length(description) BETWEEN 10 AND 1500),
 category text NOT NULL CHECK(category IN ('Textures','Audio','Models','Data','Mixed')),
 created_at timestamptz NOT NULL DEFAULT now()
);
CREATE TABLE IF NOT EXISTS jellbell_store_versions (
 asset_id uuid NOT NULL REFERENCES jellbell_store_assets(id), version text NOT NULL CHECK(version ~ '^[0-9]{1,6}\.[0-9]{1,6}\.[0-9]{1,6}$'),
 sha256 text NOT NULL CHECK(sha256 ~ '^[a-f0-9]{64}$'),
 size_bytes int NOT NULL CHECK(size_bytes BETWEEN 1 AND 3145728),
 object_key text NOT NULL UNIQUE,
 created_at timestamptz NOT NULL DEFAULT now(),
 published_at timestamptz,
 PRIMARY KEY(asset_id,version)
);
CREATE INDEX IF NOT EXISTS jellbell_store_asset_owner ON jellbell_store_assets(owner_id);
CREATE INDEX IF NOT EXISTS jellbell_store_version_latest ON jellbell_store_versions(asset_id,published_at DESC) WHERE published_at IS NOT NULL;
COMMIT;
