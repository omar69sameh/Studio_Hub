CREATE TABLE IF NOT EXISTS members (
    name text PRIMARY KEY,
    role text NOT NULL CHECK (role IN ('Admin','Designer','Creative','Accountant')),
    password_hash text NOT NULL
);
CREATE TABLE IF NOT EXISTS projects (
    id uuid PRIMARY KEY,
    version integer NOT NULL CHECK (version > 0),
    title text NOT NULL,
    agency text NOT NULL,
    status text NOT NULL CHECK (status IN ('On hold','In progress projects','In progress variations','Completed')),
    designer text REFERENCES members,
    deadline date,
    fee numeric(14,2) CHECK (fee > 0),
    currency text,
    review text NOT NULL CHECK (review IN ('Draft','Submitted','Changes requested','Approved')),
    paid boolean NOT NULL,
    CHECK ((fee IS NULL) = (currency IS NULL)),
    CHECK (status = 'On hold' OR designer IS NOT NULL),
    CHECK (status IN ('On hold','Completed') OR (deadline IS NOT NULL AND fee IS NOT NULL)),
    CHECK (NOT paid OR fee IS NOT NULL)
);
CREATE TABLE IF NOT EXISTS events (
    project_id uuid REFERENCES projects,
    version integer,
    actor text NOT NULL REFERENCES members,
    action text NOT NULL,
    recorded timestamptz NOT NULL DEFAULT now(),
    filename text,
    content bytea,
    note text,
    snapshot jsonb NOT NULL,
    PRIMARY KEY(project_id,version),
    CHECK ((filename IS NULL) = (content IS NULL))
);
CREATE INDEX IF NOT EXISTS designer_projects ON projects(designer);
CREATE TABLE IF NOT EXISTS shifts (
    member text REFERENCES members, day date, arrival timestamptz NOT NULL DEFAULT now(),
    departure timestamptz CHECK(departure>=arrival), PRIMARY KEY(member,day)
);
CREATE SEQUENCE IF NOT EXISTS invoice_numbers;
ALTER TABLE shifts ADD COLUMN IF NOT EXISTS proposed timestamptz;
ALTER TABLE shifts ADD COLUMN IF NOT EXISTS approved_by text REFERENCES members;
CREATE TABLE IF NOT EXISTS invoices(number text PRIMARY KEY, issued_by text REFERENCES members, snapshot jsonb NOT NULL);
ALTER TABLE projects ADD COLUMN IF NOT EXISTS invoice text REFERENCES invoices;
ALTER TABLE projects ADD COLUMN IF NOT EXISTS delivered date;
ALTER TABLE projects ADD COLUMN IF NOT EXISTS summary jsonb;
ALTER TABLE projects ADD COLUMN IF NOT EXISTS schedule jsonb;
ALTER TABLE projects ADD COLUMN IF NOT EXISTS notes jsonb;
UPDATE projects p SET delivered=(SELECT (max(recorded) AT TIME ZONE 'Africa/Cairo')::date
    FROM (SELECT recorded,snapshot->'Plan'->>'Status' AS status,
        lag(snapshot->'Plan'->>'Status') OVER (ORDER BY version) AS previous
        FROM events WHERE project_id=p.id) e WHERE status='Completed' AND previous IS DISTINCT FROM status)
    WHERE p.status='Completed' AND delivered IS NULL;
-- Upgrade existing 2A labs without replacing members, credentials or project history.
ALTER TABLE members DROP CONSTRAINT IF EXISTS members_role_check;
ALTER TABLE members ADD CONSTRAINT members_role_check CHECK (role IN ('Admin','Designer','Creative','Accountant','Developer'));
ALTER TABLE members ADD COLUMN IF NOT EXISTS rights integer;
ALTER TABLE members ADD COLUMN IF NOT EXISTS suspended boolean NOT NULL DEFAULT false;
ALTER TABLE members ADD COLUMN IF NOT EXISTS revision integer NOT NULL DEFAULT 1;
ALTER TABLE members ADD COLUMN IF NOT EXISTS must_change boolean NOT NULL DEFAULT true;
ALTER TABLE members ADD COLUMN IF NOT EXISTS failures integer NOT NULL DEFAULT 0;
ALTER TABLE members ADD COLUMN IF NOT EXISTS locked_until timestamptz;
CREATE TABLE IF NOT EXISTS devices (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    key_hash text NOT NULL UNIQUE,
    label text NOT NULL,
    requested_by text NOT NULL REFERENCES members,
    mode text NOT NULL CHECK (mode IN ('Pending','Studio','Personal','Developer','Blocked')),
    owner_name text REFERENCES members,
    primary_device boolean NOT NULL DEFAULT false,
    revision integer NOT NULL DEFAULT 1,
    seen timestamptz NOT NULL DEFAULT now(),
    CHECK ((mode='Personal') = (owner_name IS NOT NULL))
);
CREATE UNIQUE INDEX IF NOT EXISTS one_primary ON devices(primary_device) WHERE primary_device;
CREATE TABLE IF NOT EXISTS access_log (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    at timestamptz NOT NULL DEFAULT now(),
    actor text NOT NULL, action text NOT NULL, detail text NOT NULL
);
ALTER TABLE members ADD COLUMN IF NOT EXISTS team_lead boolean NOT NULL DEFAULT false;
ALTER TABLE members ADD COLUMN IF NOT EXISTS leader text REFERENCES members(name);
ALTER TABLE members ADD COLUMN IF NOT EXISTS last_login timestamptz;
ALTER TABLE members ADD COLUMN IF NOT EXISTS generation bigint NOT NULL DEFAULT 0;
ALTER TABLE devices ADD COLUMN IF NOT EXISTS remote_allowed boolean NOT NULL DEFAULT false;
ALTER TABLE devices ADD COLUMN IF NOT EXISTS platform text NOT NULL DEFAULT 'Unknown';
ALTER TABLE devices ADD COLUMN IF NOT EXISTS app_version text NOT NULL DEFAULT 'Unknown';
ALTER TABLE events ADD COLUMN IF NOT EXISTS device text;
ALTER TABLE access_log ADD COLUMN IF NOT EXISTS device text;
CREATE TABLE IF NOT EXISTS backup_status(
    singleton boolean PRIMARY KEY DEFAULT true CHECK(singleton),
    completed_at timestamptz NOT NULL
);
CREATE TABLE IF NOT EXISTS observations(
    at timestamptz PRIMARY KEY DEFAULT clock_timestamp(), cpu real, memory real,
    free_bytes bigint, total_bytes bigint, latency int, connections int, ollama text NOT NULL
);
CREATE TABLE IF NOT EXISTS incidents(
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    category text NOT NULL, actor text NOT NULL, device text NOT NULL, area text NOT NULL,
    version text NOT NULL, at timestamptz NOT NULL DEFAULT now(), state text NOT NULL DEFAULT 'Open',
    revision int NOT NULL DEFAULT 1, UNIQUE(category,actor,device,area)
);
CREATE TABLE IF NOT EXISTS occurrences(
    issue bigint REFERENCES incidents ON DELETE CASCADE, at timestamptz NOT NULL DEFAULT clock_timestamp()
);
CREATE INDEX IF NOT EXISTS issue_dates ON occurrences(issue,at);
CREATE TABLE IF NOT EXISTS ai_metrics(
    at timestamptz NOT NULL DEFAULT now(), kind text NOT NULL, success boolean NOT NULL, elapsed_ms int NOT NULL
);
CREATE INDEX IF NOT EXISTS event_dates ON events(recorded);
CREATE INDEX IF NOT EXISTS access_dates ON access_log(at);
ALTER TABLE members ADD COLUMN IF NOT EXISTS login_email text UNIQUE;
ALTER TABLE members ADD COLUMN IF NOT EXISTS desktop_profile jsonb;
ALTER TABLE members ADD COLUMN IF NOT EXISTS employee_number integer GENERATED BY DEFAULT AS IDENTITY;
CREATE TABLE IF NOT EXISTS desktop_clock(id boolean PRIMARY KEY CHECK(id),revision bigint NOT NULL);
INSERT INTO desktop_clock VALUES(true,1) ON CONFLICT DO NOTHING;
CREATE TABLE IF NOT EXISTS desktop_records(key text PRIMARY KEY,version bigint NOT NULL,body text NOT NULL);
CREATE TABLE IF NOT EXISTS desktop_project_counter(singleton boolean PRIMARY KEY CHECK(singleton), last_id integer NOT NULL);
INSERT INTO desktop_project_counter(singleton,last_id)
SELECT true,coalesce(max(substr(key,12)::integer),0) FROM desktop_records WHERE key ~ '^project:SH-[0-9]{3,9}$'
ON CONFLICT(singleton) DO UPDATE SET last_id=greatest(desktop_project_counter.last_id,excluded.last_id);
CREATE TABLE IF NOT EXISTS desktop_files(
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(), project text NOT NULL, author text NOT NULL,
    digest text NOT NULL, bytes bigint NOT NULL, ready boolean NOT NULL DEFAULT false,
    UNIQUE(project, author, digest)
);
CREATE TABLE IF NOT EXISTS desktop_packages(id uuid PRIMARY KEY,project text NOT NULL,author text NOT NULL,content bytea NOT NULL,created timestamptz DEFAULT now());
ALTER TABLE desktop_packages ADD COLUMN IF NOT EXISTS file_id uuid REFERENCES desktop_files(id);
CREATE TABLE IF NOT EXISTS desktop_changes(revision bigint PRIMARY KEY,actor text,device text,changed text[],at timestamptz DEFAULT now());
CREATE OR REPLACE FUNCTION desktop_accounts_changed() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    UPDATE desktop_clock SET revision=revision+1;
    RETURN NULL;
END $$;
DROP TRIGGER IF EXISTS desktop_directory ON members;
CREATE TRIGGER desktop_directory AFTER INSERT OR UPDATE OF role,rights,suspended,leader,login_email,desktop_profile
ON members FOR EACH STATEMENT EXECUTE FUNCTION desktop_accounts_changed();
DROP TRIGGER IF EXISTS desktop_shifts ON shifts;
CREATE TRIGGER desktop_shifts AFTER INSERT OR UPDATE ON shifts FOR EACH STATEMENT EXECUTE FUNCTION desktop_accounts_changed();
CREATE TABLE IF NOT EXISTS launcher_origin(singleton boolean PRIMARY KEY CHECK(singleton));
ALTER TABLE devices ADD COLUMN IF NOT EXISTS daily_progress boolean NOT NULL DEFAULT false;
ALTER TABLE desktop_records ADD COLUMN IF NOT EXISTS expiry date;
ALTER TABLE desktop_records ADD COLUMN IF NOT EXISTS visibility text;
DELETE FROM desktop_records WHERE expiry<=(now() AT TIME ZONE 'Africa/Cairo')::date;
CREATE TABLE IF NOT EXISTS desktop_invoice_numbers(number text PRIMARY KEY,id text NOT NULL);
ALTER TABLE desktop_changes ADD COLUMN IF NOT EXISTS details jsonb;
