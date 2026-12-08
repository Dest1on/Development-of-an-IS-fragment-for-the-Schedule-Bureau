\set ON_ERROR_STOP on
\encoding UTF8
SET search_path TO pg_catalog;
DO $$
DECLARE source_db pg_database%ROWTYPE;
BEGIN
  IF current_database() <> 'postgres' THEN
    RAISE EXCEPTION 'Connect to the postgres maintenance database';
  END IF;
  IF EXISTS (SELECT FROM pg_database WHERE datname = 'schedule_bureau_course_dev') THEN
    RAISE EXCEPTION 'Target already exists. No replacement is allowed.';
  END IF;
  IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = current_user AND rolsuper) THEN
    RAISE EXCEPTION 'Use an existing PostgreSQL superuser to preserve owners and grants';
  END IF;
  SELECT * INTO STRICT source_db FROM pg_database WHERE datname = 'schedule_bureau_lr4';
  IF source_db.datistemplate OR NOT source_db.datallowconn OR source_db.datlocprovider NOT IN ('c','i','b') THEN
    RAISE EXCEPTION 'Inspect source database options before copying';
  END IF;
  IF EXISTS (SELECT FROM pg_db_role_setting WHERE setdatabase = source_db.oid)
    OR EXISTS (SELECT FROM pg_shseclabel WHERE classoid = 'pg_database'::regclass AND objoid = source_db.oid) THEN
    RAISE EXCEPTION 'Review source database settings and security labels before copying';
  END IF;
  IF EXISTS (SELECT FROM aclexplode(source_db.datacl) WHERE grantor <> source_db.datdba) THEN
    RAISE EXCEPTION 'Review database grants issued by roles other than the source owner';
  END IF;
END $$;

SELECT format('CREATE DATABASE schedule_bureau_course_dev TEMPLATE template0 OWNER %I ENCODING %L LOCALE_PROVIDER %s LC_COLLATE %L LC_CTYPE %L %s TABLESPACE %I CONNECTION LIMIT %s',
  pg_get_userbyid(d.datdba), pg_encoding_to_char(d.encoding),
  CASE d.datlocprovider WHEN 'c' THEN 'libc' WHEN 'i' THEN 'icu' WHEN 'b' THEN 'builtin' END,
  d.datcollate, d.datctype,
  CASE d.datlocprovider WHEN 'i' THEN concat(format('ICU_LOCALE %L',d.datlocale),CASE WHEN d.daticurules IS NOT NULL THEN format(' ICU_RULES %L',d.daticurules) END)
    WHEN 'b' THEN format('BUILTIN_LOCALE %L',d.datlocale) ELSE '' END,
  t.spcname,d.datconnlimit)
FROM pg_database d JOIN pg_tablespace t ON t.oid=d.dattablespace
WHERE d.datname='schedule_bureau_lr4'
\gexec

BEGIN;
SELECT format('SET LOCAL ROLE %I',pg_get_userbyid(datdba))
FROM pg_database WHERE datname='schedule_bureau_lr4'
\gexec

SELECT format('REVOKE ALL ON DATABASE schedule_bureau_course_dev FROM PUBLIC, %I',pg_get_userbyid(datdba))
FROM pg_database WHERE datname='schedule_bureau_lr4' AND datacl IS NOT NULL
\gexec

SELECT format('GRANT %s ON DATABASE schedule_bureau_course_dev TO %s%s',
  a.privilege_type, CASE WHEN a.grantee=0 THEN 'PUBLIC' ELSE quote_ident(pg_get_userbyid(a.grantee)) END,
  CASE WHEN a.is_grantable THEN ' WITH GRANT OPTION' ELSE '' END)
FROM pg_database d CROSS JOIN LATERAL aclexplode(d.datacl) a
WHERE d.datname='schedule_bureau_lr4'
ORDER BY a.grantee,a.privilege_type
\gexec

SELECT format('COMMENT ON DATABASE schedule_bureau_course_dev IS %L', shobj_description(oid,'pg_database'))
FROM pg_database WHERE datname='schedule_bureau_lr4' AND shobj_description(oid,'pg_database') IS NOT NULL
\gexec
COMMIT;
