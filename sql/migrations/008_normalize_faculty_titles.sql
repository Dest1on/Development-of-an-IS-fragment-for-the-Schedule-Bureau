\encoding UTF8
SET LOCAL search_path=pg_catalog;

DO $$
DECLARE
  prefix constant text := '^ЛР4:[[:space:]]*';
  renamed_count integer;
BEGIN
  IF current_database() <> 'schedule_bureau_course_dev'
     OR (SELECT array_agg(version ORDER BY version) FROM app.schema_migrations)
        IS DISTINCT FROM ARRAY[1,2,3,4,5,6,7] THEN
    RAISE EXCEPTION 'Faculty title cleanup requires migration 007 on the development database';
  END IF;

  LOCK TABLE public."Факультет" IN SHARE ROW EXCLUSIVE MODE;
  IF EXISTS (SELECT FROM public."Факультет" WHERE "Название" ~ prefix AND btrim(regexp_replace("Название",prefix,''))='')
     OR EXISTS (
       SELECT FROM public."Факультет"
       GROUP BY lower(btrim(regexp_replace("Название",prefix,'')))
       HAVING count(*)>1 AND bool_or("Название" ~ prefix)
     ) THEN
    RAISE EXCEPTION 'Removing the lab prefix would leave an empty or duplicate faculty title';
  END IF;

  UPDATE public."Факультет" SET "Название"=regexp_replace("Название",prefix,'') WHERE "Название" ~ prefix;
  GET DIAGNOSTICS renamed_count=ROW_COUNT;
  RAISE NOTICE 'Removed the lab prefix from % faculty names',renamed_count;
END $$;

INSERT INTO app.schema_migrations(version) VALUES (8);
