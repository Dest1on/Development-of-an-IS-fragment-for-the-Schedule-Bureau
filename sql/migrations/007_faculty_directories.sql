\encoding UTF8
SET LOCAL search_path=pg_catalog;
DO $$
BEGIN
  IF current_database() <> 'schedule_bureau_course_dev'
     OR (SELECT array_agg(version ORDER BY version) FROM app.schema_migrations)
        IS DISTINCT FROM ARRAY[1,2,3,4,5,6] THEN
    RAISE EXCEPTION 'Department and specialty directories require migration 006 on the development database';
  END IF;
END $$;

GRANT SELECT (id,"Название","Код факультета"), INSERT ("Название","Код факультета"),
    UPDATE ("Название","Код факультета"), DELETE ON public."Кафедра" TO pg_database_owner;
GRANT SELECT (id,"Шифр","Название","Код факультета"), INSERT ("Шифр","Название","Код факультета"),
    UPDATE ("Шифр","Название","Код факультета"), DELETE ON public."Специальность" TO pg_database_owner;
GRANT USAGE ON SEQUENCE public."Кафедра_id_seq", public."Специальность_id_seq" TO pg_database_owner;

SET LOCAL ROLE pg_database_owner;

CREATE FUNCTION app.require_directory(p_token text, p_kind text, p_action text)
RETURNS app.users
LANGUAGE plpgsql STABLE SET search_path=pg_catalog,pg_temp
AS $$
DECLARE
  menu_code text := CASE p_kind WHEN 'departments' THEN 'reference.departments'
      WHEN 'specialties' THEN 'reference.specialties' END;
  actor_id bigint;
  actor app.users%ROWTYPE;
BEGIN
  IF menu_code IS NULL THEN
    RAISE EXCEPTION USING ERRCODE='22023', MESSAGE='Unknown faculty directory';
  END IF;
  actor_id := app.require_permission(p_token,menu_code,p_action);
  SELECT * INTO STRICT actor FROM app.users WHERE user_id=actor_id;
  IF (p_action='R' AND actor.role_id NOT IN (1,2,3)) OR (p_action<>'R' AND actor.role_id<>1) THEN
    RAISE EXCEPTION USING ERRCODE='42501', MESSAGE='Faculty directory permission denied';
  END IF;
  RETURN actor;
END $$;

CREATE FUNCTION app_api.list_directory(p_token text, p_kind text)
RETURNS TABLE(id integer, name text, code text, faculty_id integer, faculty_name text)
LANGUAGE plpgsql STABLE SECURITY DEFINER
SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
DECLARE actor app.users%ROWTYPE := app.require_directory(p_token,p_kind,'R');
BEGIN
  IF p_kind='departments' THEN
    RETURN QUERY SELECT d.id,d."Название"::text,NULL::text,f.id,f."Название"::text
      FROM public."Кафедра" d JOIN public."Факультет" f ON f.id=d."Код факультета"
      WHERE actor.role_id=1 OR f.id=actor.faculty_id ORDER BY d.id;
  ELSE
    RETURN QUERY SELECT s.id,s."Название"::text,s."Шифр"::text,f.id,f."Название"::text
      FROM public."Специальность" s JOIN public."Факультет" f ON f.id=s."Код факультета"
      WHERE actor.role_id=1 OR f.id=actor.faculty_id ORDER BY s.id;
  END IF;
END $$;

CREATE FUNCTION app_api.save_directory(
    p_token text, p_kind text, p_id integer, p_previous_name text, p_previous_code text,
    p_previous_faculty integer, p_name text, p_code text, p_faculty integer)
RETURNS integer
LANGUAGE plpgsql SECURITY DEFINER
SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
DECLARE
  directory_name text := btrim(p_name);
  directory_code text := btrim(p_code);
  saved_id integer;
BEGIN
  PERFORM app.require_directory(p_token,p_kind,CASE WHEN p_id IS NULL THEN 'W' ELSE 'E' END);
  IF directory_name IS NULL OR length(directory_name) NOT BETWEEN 1 AND 200 OR p_faculty IS NULL THEN
    RAISE EXCEPTION USING ERRCODE='22023', MESSAGE='Invalid directory name or faculty';
  END IF;
  IF p_kind='specialties' AND (directory_code IS NULL OR length(directory_code) NOT BETWEEN 1 AND 30) THEN
    RAISE EXCEPTION USING ERRCODE='22023', MESSAGE='A specialty code must have between 1 and 30 characters';
  END IF;

  IF p_kind='departments' THEN
    LOCK TABLE public."Кафедра" IN SHARE ROW EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM public."Кафедра" d WHERE d.id IS DISTINCT FROM p_id
        AND d."Код факультета"=p_faculty AND lower(btrim(d."Название"))=lower(directory_name)) THEN
      RAISE EXCEPTION USING ERRCODE='23505', MESSAGE='A department with this name exists in the faculty',
          CONSTRAINT='directory_department_name';
    END IF;
    IF p_id IS NULL THEN
      INSERT INTO public."Кафедра" ("Название","Код факультета")
      VALUES (directory_name,p_faculty) RETURNING id INTO saved_id;
    ELSE
      UPDATE public."Кафедра" SET "Название"=directory_name,"Код факультета"=p_faculty
      WHERE id=p_id AND "Название"=p_previous_name AND "Код факультета"=p_previous_faculty
      RETURNING id INTO saved_id;
    END IF;
  ELSE
    LOCK TABLE public."Специальность" IN SHARE ROW EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM public."Специальность" s WHERE s.id IS DISTINCT FROM p_id
        AND s."Код факультета"=p_faculty AND lower(btrim(s."Шифр"))=lower(directory_code)) THEN
      RAISE EXCEPTION USING ERRCODE='23505', MESSAGE='A specialty with this code exists in the faculty',
          CONSTRAINT='directory_specialty_code';
    END IF;
    IF p_id IS NULL THEN
      INSERT INTO public."Специальность" ("Шифр","Название","Код факультета")
      VALUES (directory_code,directory_name,p_faculty) RETURNING id INTO saved_id;
    ELSE
      IF p_faculty IS DISTINCT FROM p_previous_faculty THEN
        -- Group faculty is derived from the specialty in its study plan.
        PERFORM 1 FROM public."Специальность"
        WHERE id=p_id AND "Шифр"=p_previous_code AND "Название"=p_previous_name AND "Код факультета"=p_previous_faculty
        FOR UPDATE;
        IF FOUND AND EXISTS (SELECT FROM public."Учебный план" WHERE "Код специальности"=p_id) THEN
          RAISE EXCEPTION USING ERRCODE='23503', CONSTRAINT='directory_specialty_faculty',
              MESSAGE='A specialty with a study plan must keep its faculty';
        END IF;
      END IF;
      UPDATE public."Специальность" SET "Шифр"=directory_code,"Название"=directory_name,"Код факультета"=p_faculty
      WHERE id=p_id AND "Шифр"=p_previous_code AND "Название"=p_previous_name AND "Код факультета"=p_previous_faculty
      RETURNING id INTO saved_id;
    END IF;
  END IF;
  IF saved_id IS NULL THEN
    RAISE EXCEPTION USING ERRCODE='40001', MESSAGE='The directory entry changed after it was loaded';
  END IF;
  RETURN saved_id;
END $$;

CREATE FUNCTION app_api.delete_directory(
    p_token text, p_kind text, p_id integer, p_previous_name text, p_previous_code text, p_previous_faculty integer)
RETURNS void
LANGUAGE plpgsql SECURITY DEFINER
SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
BEGIN
  PERFORM app.require_directory(p_token,p_kind,'D');
  IF p_kind='departments' THEN
    DELETE FROM public."Кафедра" WHERE id=p_id AND "Название"=p_previous_name AND "Код факультета"=p_previous_faculty;
  ELSE
    DELETE FROM public."Специальность"
    WHERE id=p_id AND "Шифр"=p_previous_code AND "Название"=p_previous_name AND "Код факультета"=p_previous_faculty;
  END IF;
  IF NOT FOUND THEN
    RAISE EXCEPTION USING ERRCODE='40001', MESSAGE='The directory entry changed after it was loaded';
  END IF;
END $$;

REVOKE ALL ON FUNCTION app.require_directory(text,text,text) FROM PUBLIC;
REVOKE ALL ON FUNCTION app_api.list_directory(text,text),
    app_api.save_directory(text,text,integer,text,text,integer,text,text,integer),
    app_api.delete_directory(text,text,integer,text,text,integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION app_api.list_directory(text,text),
    app_api.save_directory(text,text,integer,text,text,integer,text,text,integer),
    app_api.delete_directory(text,text,integer,text,text,integer) TO schedule_bureau_client;

UPDATE app.menu_items SET is_implemented=true WHERE code IN ('reference.departments','reference.specialties');
RESET ROLE;
INSERT INTO app.schema_migrations(version) VALUES (7);
