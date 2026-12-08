\encoding UTF8
SET LOCAL search_path=pg_catalog;
DO $$
BEGIN
  IF current_database() <> 'schedule_bureau_course_dev'
     OR (SELECT array_agg(version ORDER BY version) FROM app.schema_migrations)
        IS DISTINCT FROM ARRAY[1,2,3,4,5] THEN
    RAISE EXCEPTION 'Faculty editing requires the development database at migration 005';
  END IF;
END $$;

GRANT INSERT ("Название"), UPDATE ("Название"), DELETE ON public."Факультет" TO pg_database_owner;
GRANT USAGE ON SEQUENCE public."Факультет_id_seq" TO pg_database_owner;
SET LOCAL ROLE pg_database_owner;

CREATE FUNCTION app_api.save_faculty(p_token text, p_id integer, p_previous_name text, p_name text)
RETURNS integer
LANGUAGE plpgsql SECURITY DEFINER
SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
DECLARE
  actor bigint := app.require_permission(p_token,'reference.faculties',CASE WHEN p_id IS NULL THEN 'W' ELSE 'E' END);
  faculty_name text := btrim(p_name);
  saved_id integer;
BEGIN
  IF NOT EXISTS (SELECT FROM app.users WHERE user_id=actor AND role_id=1) THEN
    RAISE EXCEPTION USING ERRCODE='42501', MESSAGE='Only an administrator can save faculties';
  END IF;
  IF faculty_name IS NULL OR length(faculty_name) NOT BETWEEN 1 AND 200 THEN
    RAISE EXCEPTION USING ERRCODE='22023', MESSAGE='Invalid faculty name';
  END IF;

  LOCK TABLE public."Факультет" IN SHARE ROW EXCLUSIVE MODE;
  IF p_id IS NOT NULL AND NOT EXISTS (
    SELECT FROM public."Факультет" WHERE id=p_id AND "Название"=p_previous_name
  ) THEN
    RAISE EXCEPTION USING ERRCODE='40001', MESSAGE='The faculty changed after it was loaded';
  END IF;
  IF EXISTS (
    SELECT FROM public."Факультет"
    WHERE id IS DISTINCT FROM p_id AND lower(btrim("Название"))=lower(faculty_name)
  ) THEN
    RAISE EXCEPTION USING ERRCODE='23505', MESSAGE='A faculty with this name exists',
        CONSTRAINT='faculty_name_duplicate';
  END IF;

  IF p_id IS NULL THEN
    INSERT INTO public."Факультет" ("Название") VALUES (faculty_name) RETURNING id INTO saved_id;
  ELSE
    UPDATE public."Факультет" SET "Название"=faculty_name WHERE id=p_id RETURNING id INTO saved_id;
  END IF;
  RETURN saved_id;
END $$;

CREATE FUNCTION app_api.delete_faculty(p_token text, p_id integer, p_previous_name text)
RETURNS void
LANGUAGE plpgsql SECURITY DEFINER
SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
DECLARE actor bigint := app.require_permission(p_token,'reference.faculties','D');
BEGIN
  IF NOT EXISTS (SELECT FROM app.users WHERE user_id=actor AND role_id=1) THEN
    RAISE EXCEPTION USING ERRCODE='42501', MESSAGE='Only an administrator can delete faculties';
  END IF;
  DELETE FROM public."Факультет" WHERE id=p_id AND "Название"=p_previous_name;
  IF NOT FOUND THEN
    RAISE EXCEPTION USING ERRCODE='40001', MESSAGE='The faculty changed after it was loaded';
  END IF;
END $$;

REVOKE ALL ON FUNCTION app_api.save_faculty(text,integer,text,text),
    app_api.delete_faculty(text,integer,text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION app_api.save_faculty(text,integer,text,text),
    app_api.delete_faculty(text,integer,text) TO schedule_bureau_client;

RESET ROLE;
INSERT INTO app.schema_migrations(version) VALUES (6);
