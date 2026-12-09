\set ON_ERROR_STOP on
\encoding UTF8
BEGIN;
SET LOCAL search_path=pg_catalog;
SET LOCAL password_encryption='scram-sha-256';
SET LOCAL log_statement='none';
SET LOCAL log_min_duration_statement=-1;
SET LOCAL log_min_duration_sample=-1;
DO $$
DECLARE
  versions integer[];
  latest integer;
BEGIN
  SELECT array_agg(version ORDER BY version),max(version) INTO versions,latest FROM app.schema_migrations;
  IF current_database() <> 'schedule_bureau_course_dev'
      OR latest IS NULL OR latest NOT BETWEEN 4 AND 17
      OR versions IS DISTINCT FROM ARRAY(SELECT generate_series(1,latest)) THEN
    RAISE EXCEPTION 'Application login requires migrations 001 through at least 004 on the development database';
  END IF;
  IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname='schedule_bureau_client' AND NOT rolcanlogin) THEN
    RAISE EXCEPTION 'The application login is already enabled or missing; no credentials were changed';
  END IF;
END $$;
\password schedule_bureau_client
DO $$
BEGIN
  IF NOT EXISTS (SELECT FROM pg_authid WHERE rolname='schedule_bureau_client' AND rolpassword IS NOT NULL) THEN
    RAISE EXCEPTION 'A password is required';
  END IF;
END $$;
ALTER ROLE schedule_bureau_client LOGIN;
COMMIT;
