\set ON_ERROR_STOP on
\encoding UTF8
BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;
SET LOCAL search_path TO pg_catalog;
SET LOCAL timezone TO 'UTC';
SET LOCAL statement_timeout TO '60s';

SELECT jsonb_build_object('kind','database', 'owner',pg_get_userbyid(datdba),
  'encoding',pg_encoding_to_char(encoding),'provider',datlocprovider, 'collate',datcollate,
  'ctype',datctype,'locale',datlocale,'icu_rules',daticurules,'collation_version',datcollversion,
  'tablespace',dattablespace,'connection_limit',datconnlimit,'allows_connections',datallowconn,
  'is_template',datistemplate,'comment',shobj_description(oid,'pg_database'),'acl_is_default',datacl IS NULL,
  'acl',(SELECT jsonb_agg(to_jsonb(a) ORDER BY a.grantee,a.grantor,a.privilege_type,a.is_grantable)
    FROM aclexplode(coalesce(d.datacl,acldefault('d',d.datdba))) a))
FROM pg_database d WHERE datname=current_database();

SELECT jsonb_build_object('kind','inventory','counts',jsonb_build_object(
 'tables',(SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='public' AND c.relkind IN ('r','p')),
 'views',(SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='public' AND c.relkind='v'),
 'materialized_views',(SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='public' AND c.relkind='m'),
 'indexes',(SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='public' AND c.relkind IN ('i','I')),
 'constraints',(SELECT count(*) FROM pg_constraint c JOIN pg_namespace n ON n.oid=c.connamespace WHERE n.nspname='public'),
 'functions',(SELECT count(*) FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace WHERE n.nspname='public' AND p.prokind='f'),
 'procedures',(SELECT count(*) FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace WHERE n.nspname='public' AND p.prokind='p'),
 'triggers',(SELECT count(*) FROM pg_trigger t JOIN pg_class c ON c.oid=t.tgrelid JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='public' AND NOT t.tgisinternal),
 'internal_triggers',(SELECT count(*) FROM pg_trigger t JOIN pg_class c ON c.oid=t.tgrelid JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='public' AND t.tgisinternal)));

SELECT format($q$SELECT jsonb_build_object('kind',%L,'object',%L,'rows',count(*),
  'sha256',encode(sha256(convert_to(coalesce(string_agg(x.value,E'\n' ORDER BY x.value COLLATE "C"),''),'UTF8')),'hex'))
  FROM (SELECT to_jsonb(t)::text AS value FROM %I.%I t) x;$q$,
  CASE c.relkind WHEN 'm' THEN 'materialized_view' ELSE 'table' END,
  format('%I.%I',n.nspname,c.relname),n.nspname,c.relname)
FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
WHERE n.nspname !~ '^pg_' AND n.nspname <> 'information_schema' AND c.relkind IN ('r','p','m')
  AND (c.relkind<>'m' OR c.relispopulated)
ORDER BY n.nspname COLLATE "C",c.relname COLLATE "C"
\gexec

SELECT format($q$SELECT jsonb_build_object('kind','sequence','object',%L,'last_value',last_value,'is_called',is_called) FROM %I.%I;$q$,
  format('%I.%I',n.nspname,c.relname),n.nspname,c.relname)
FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
WHERE n.nspname !~ '^pg_' AND n.nspname <> 'information_schema' AND c.relkind='S'
ORDER BY n.nspname COLLATE "C",c.relname COLLATE "C"
\gexec
ROLLBACK;
