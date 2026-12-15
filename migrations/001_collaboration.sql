BEGIN;
CREATE TABLE IF NOT EXISTS jb_collab_projects (
  id uuid PRIMARY KEY,
  owner_id text NOT NULL REFERENCES public.jellbell_accounts(id) ON DELETE RESTRICT,
  name text NOT NULL CHECK (char_length(name) BETWEEN 1 AND 100),
  revision integer NOT NULL DEFAULT 1 CHECK (revision > 0),
  updated_at timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS jb_collab_projects_owner ON jb_collab_projects(owner_id, updated_at DESC);

CREATE TABLE IF NOT EXISTS jb_collab_members (
  project_id uuid NOT NULL REFERENCES jb_collab_projects(id) ON DELETE CASCADE,
  account_id text NOT NULL REFERENCES public.jellbell_accounts(id) ON DELETE CASCADE,
  username_snapshot text NOT NULL,
  role text NOT NULL CHECK (role IN ('viewer','editor')),
  PRIMARY KEY (project_id, account_id)
);
CREATE INDEX IF NOT EXISTS jb_collab_members_account ON jb_collab_members(account_id, project_id);

CREATE TABLE IF NOT EXISTS jb_collab_snapshots (
  project_id uuid NOT NULL REFERENCES jb_collab_projects(id) ON DELETE CASCADE,
  revision integer NOT NULL CHECK (revision > 0),
  snapshot jsonb NOT NULL CHECK (jsonb_typeof(snapshot)='object'),
  authored_at timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (project_id, revision)
);

-- Use only the server database connection. Public roles get no access.
REVOKE ALL ON jb_collab_projects, jb_collab_members, jb_collab_snapshots FROM PUBLIC;
COMMIT;
