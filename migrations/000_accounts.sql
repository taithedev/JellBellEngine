CREATE TABLE IF NOT EXISTS public.jellbell_accounts (
  id text PRIMARY KEY CHECK (char_length(id) BETWEEN 1 AND 200),
  username text UNIQUE NOT NULL CHECK (username ~ '^[a-z0-9_]{3,24}$'),
  created_at timestamptz NOT NULL DEFAULT now()
);
