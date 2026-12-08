\encoding UTF8
SET LOCAL search_path=pg_catalog;
DO $$
BEGIN
  IF current_database() <> 'schedule_bureau_course_dev'
     OR (SELECT array_agg(version ORDER BY version) FROM app.schema_migrations)
        IS DISTINCT FROM ARRAY[1,2,3,4,5,6,7,8] THEN
    RAISE EXCEPTION 'Resource catalogs require migration 008 on the development database';
  END IF;
END $$;

GRANT SELECT, INSERT, UPDATE, DELETE ON public."Учебная группа", public."Преподаватель",
  public."Дисциплина", public."Аудитория", public."Должность", public."Учёная степень",
  public."Форма контроля" TO pg_database_owner;
GRANT USAGE ON SEQUENCE public."Учебная группа_id_seq", public."Преподаватель_id_seq",
  public."Дисциплина_id_seq", public."Аудитория_id_seq", public."Должность_id_seq",
  public."Учёная степень_id_seq", public."Форма контроля_id_seq" TO pg_database_owner;

SET LOCAL ROLE pg_database_owner;

CREATE TABLE app.reference_catalogs (
  code text PRIMARY KEY REFERENCES app.menu_items(code),
  source_table regclass NOT NULL UNIQUE,
  editable_fields text[] NOT NULL,
  unique_code_field text
);
INSERT INTO app.reference_catalogs VALUES
  ('reference.groups','public."Учебная группа"',ARRAY['Шифр группы','Год набора','Количество студентов'],'Шифр группы'),
  ('reference.teachers','public."Преподаватель"',
    ARRAY['Фамилия','Имя','Отчество','Учёное звание','Код кафедры','Код должности'],NULL),
  ('reference.disciplines','public."Дисциплина"',ARRAY['Название'],NULL),
  ('reference.rooms','public."Аудитория"',ARRAY['Шифр аудитории','Количество посадочных мест','Назначение'],'Шифр аудитории'),
  ('reference.positions','public."Должность"',ARRAY['Название'],NULL),
  ('reference.degrees','public."Учёная степень"',ARRAY['Название'],NULL),
  ('reference.control-forms','public."Форма контроля"',ARRAY['Название'],NULL);

CREATE VIEW app.reference_rows (code,id,raw_fields,labels,faculty_id) AS
  SELECT 'reference.groups',g.id,to_jsonb(g),
         jsonb_build_object('Факультет',f."Название"),f.id
  FROM public."Учебная группа" g LEFT JOIN public."Факультет" f ON f.id=app.group_faculty(g.id)
  UNION ALL
  SELECT 'reference.teachers',t.id,to_jsonb(t),
         jsonb_build_object('Код кафедры',d."Название",'Код должности',p."Название"),d."Код факультета"
  FROM public."Преподаватель" t JOIN public."Кафедра" d ON d.id=t."Код кафедры"
  JOIN public."Должность" p ON p.id=t."Код должности"
  UNION ALL
  SELECT 'reference.disciplines',d.id,to_jsonb(d),'{}'::jsonb,NULL FROM public."Дисциплина" d
  UNION ALL
  SELECT 'reference.rooms',r.id,to_jsonb(r),'{}'::jsonb,NULL FROM public."Аудитория" r
  UNION ALL
  SELECT 'reference.positions',p.id,to_jsonb(p),'{}'::jsonb,NULL FROM public."Должность" p
  UNION ALL
  SELECT 'reference.degrees',d.id,to_jsonb(d),'{}'::jsonb,NULL FROM public."Учёная степень" d
  UNION ALL
  SELECT 'reference.control-forms',f.id,to_jsonb(f),'{}'::jsonb,NULL FROM public."Форма контроля" f;

CREATE FUNCTION app_api.list_reference(p_token text,p_code text)
RETURNS TABLE(id integer,row_values jsonb,labels jsonb)
LANGUAGE plpgsql STABLE SECURITY DEFINER
SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
DECLARE
  actor app.users%ROWTYPE;
  fields text[];
BEGIN
  SELECT u.* INTO STRICT actor FROM app.users u WHERE u.user_id=app.require_permission(p_token,p_code,'R');
  SELECT c.editable_fields INTO fields FROM app.reference_catalogs c WHERE c.code=p_code;
  IF NOT FOUND THEN
    RAISE EXCEPTION USING ERRCODE='22023',MESSAGE='Unknown reference catalog';
  END IF;

  RETURN QUERY
  SELECT r.id,
         (SELECT jsonb_object_agg(field,r.raw_fields->>field) FROM unnest(fields) AS field),
         r.labels
  FROM app.reference_rows r
  WHERE r.code=p_code AND CASE
    WHEN actor.role_id=1 THEN true
    WHEN actor.role_id IN (2,3) THEN
      p_code NOT IN ('reference.groups','reference.teachers') OR r.faculty_id=actor.faculty_id
    WHEN actor.role_id=4 AND p_code='reference.teachers' THEN r.id=actor.teacher_id
    WHEN actor.role_id=4 AND p_code='reference.groups' THEN EXISTS (
      SELECT FROM public."Участие групп в занятиях" g
      JOIN public."Проведение занятий" t USING ("Код занятия")
      WHERE g."Код группы"=r.id AND t."Код преподавателя"=actor.teacher_id
    )
    WHEN actor.role_id=4 AND p_code IN ('reference.disciplines','reference.rooms') THEN EXISTS (
      SELECT FROM public."Занятие" l
      JOIN public."Проведение занятий" t ON t."Код занятия"=l.id
      WHERE t."Код преподавателя"=actor.teacher_id AND
        r.id=CASE WHEN p_code='reference.rooms' THEN l."Код аудитории" ELSE l."Код дисциплины" END
    )
    ELSE false END
  ORDER BY r.id;
END $$;

CREATE FUNCTION app_api.reference_options(p_token text,p_code text)
RETURNS TABLE(field text,value text,label text)
LANGUAGE plpgsql STABLE SECURITY DEFINER
SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
DECLARE actor_id bigint := app.require_permission(p_token,p_code,'R');
BEGIN
  IF p_code<>'reference.teachers' OR NOT EXISTS (SELECT FROM app.users WHERE user_id=actor_id AND role_id=1) THEN
    RAISE EXCEPTION USING ERRCODE='42501',MESSAGE='Reference options are not available';
  END IF;
  PERFORM app.require_permission(p_token,'reference.departments','R');
  PERFORM app.require_permission(p_token,'reference.positions','R');
  RETURN QUERY
    SELECT 'Код кафедры',d.id::text,concat(d."Название",' · ',f."Название")
    FROM public."Кафедра" d JOIN public."Факультет" f ON f.id=d."Код факультета"
    UNION ALL SELECT 'Код должности',p.id::text,p."Название"::text FROM public."Должность" p
    UNION ALL SELECT 'Учёное звание',t::text,t::text FROM unnest(enum_range(NULL::public."учёное_звание")) AS t
    ORDER BY 1,3,2;
END $$;

CREATE FUNCTION app.check_resource_fields(p_code text,p_id integer,p_old jsonb,p_new jsonb)
RETURNS void
LANGUAGE plpgsql SET search_path=pg_catalog,pg_temp
AS $$
DECLARE
  new_year integer;
  new_size integer;
BEGIN
  IF p_code='reference.groups' THEN
    new_year := (p_new->>'Год набора')::integer;
    new_size := (p_new->>'Количество студентов')::integer;
    IF new_year NOT BETWEEN 1 AND 9999 OR new_size NOT BETWEEN 1 AND 32767 THEN
      RAISE EXCEPTION USING ERRCODE='22023',MESSAGE='Invalid enrollment year or group size';
    END IF;
    IF p_old->>'Год набора' IS DISTINCT FROM p_new->>'Год набора' AND EXISTS (
      SELECT FROM public."Обучение групп" a JOIN public."Учебный план" p ON p.id=a."Код плана"
      WHERE a."Код группы"=p_id AND p."Год набора"<>new_year
    ) THEN
      RAISE EXCEPTION USING ERRCODE='23514',CONSTRAINT='reference_group_plan_year',
        MESSAGE='Enrollment year conflicts with the assigned study plan';
    END IF;
    IF new_size>(p_old->>'Количество студентов')::integer AND EXISTS (
      SELECT FROM public."Участие групп в занятиях" affected
      JOIN public."Занятие" l ON l.id=affected."Код занятия"
      JOIN public."Аудитория" r ON r.id=l."Код аудитории"
      JOIN public."Участие групп в занятиях" m ON m."Код занятия"=l.id
      JOIN public."Учебная группа" g ON g.id=m."Код группы"
      WHERE affected."Код группы"=p_id
      GROUP BY l.id,r."Количество посадочных мест"
      HAVING sum(CASE WHEN g.id=p_id THEN new_size ELSE g."Количество студентов" END)>r."Количество посадочных мест"
    ) THEN
      RAISE EXCEPTION USING ERRCODE='23514',CONSTRAINT='reference_lesson_capacity',
        MESSAGE='The group would exceed a scheduled room capacity';
    END IF;
  ELSIF p_code='reference.rooms' THEN
    new_size := (p_new->>'Количество посадочных мест')::integer;
    IF new_size NOT BETWEEN 1 AND 32767 THEN
      RAISE EXCEPTION USING ERRCODE='22023',MESSAGE='Invalid room capacity';
    END IF;
    IF new_size<(p_old->>'Количество посадочных мест')::integer AND EXISTS (
      SELECT FROM public."Занятие" l
      JOIN public."Участие групп в занятиях" m ON m."Код занятия"=l.id
      JOIN public."Учебная группа" g ON g.id=m."Код группы"
      WHERE l."Код аудитории"=p_id GROUP BY l.id HAVING sum(g."Количество студентов")>new_size
    ) THEN
      RAISE EXCEPTION USING ERRCODE='23514',CONSTRAINT='reference_lesson_capacity',
        MESSAGE='The room would not fit a scheduled group';
    END IF;
  END IF;
END $$;

CREATE FUNCTION app_api.change_reference(
    p_token text,p_code text,p_action text,p_id integer,p_original jsonb,p_values jsonb)
RETURNS integer
LANGUAGE plpgsql SECURITY DEFINER
SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
SET client_min_messages=warning
AS $$
DECLARE
  actor_id bigint := app.require_permission(p_token,p_code,p_action);
  catalog app.reference_catalogs%ROWTYPE;
  current_values jsonb;
  clean_values jsonb;
  duplicate boolean;
  columns text;
  selections text;
  assignments text;
  saved_id integer;
BEGIN
  IF NOT EXISTS (SELECT FROM app.users WHERE user_id=actor_id AND role_id=1) THEN
    RAISE EXCEPTION USING ERRCODE='42501',MESSAGE='Reference changes require an administrator';
  END IF;
  SELECT * INTO catalog FROM app.reference_catalogs WHERE code=p_code;
  IF NOT FOUND OR p_action NOT IN ('W','E','D') OR (p_action='W')<>(p_id IS NULL) THEN
    RAISE EXCEPTION USING ERRCODE='22023',MESSAGE='Unknown reference catalog or operation';
  END IF;

  IF p_code IN ('reference.groups','reference.rooms') THEN
    PERFORM app.lock_schedule_write();
    EXECUTE format('LOCK TABLE %s IN SHARE ROW EXCLUSIVE MODE',catalog.source_table);
  END IF;
  IF p_id IS NOT NULL THEN
    EXECUTE format(
      'SELECT (SELECT jsonb_object_agg(field,to_jsonb(r)->>field) FROM unnest($2) AS field)
       FROM %s r WHERE r.id=$1 FOR UPDATE',catalog.source_table)
      INTO current_values USING p_id,catalog.editable_fields;
    IF current_values IS NULL OR current_values IS DISTINCT FROM p_original THEN
      RAISE EXCEPTION USING ERRCODE='40001',MESSAGE='The reference row changed after it was loaded';
    END IF;
  END IF;
  IF p_action='D' THEN
    EXECUTE format('DELETE FROM %s WHERE id=$1',catalog.source_table) USING p_id;
    RETURN p_id;
  END IF;

  IF jsonb_typeof(p_values) IS DISTINCT FROM 'object' THEN
    RAISE EXCEPTION USING ERRCODE='22023',MESSAGE='Reference fields must be a JSON object';
  END IF;
  IF ARRAY(SELECT key FROM jsonb_object_keys(p_values) AS key ORDER BY key)
     <> ARRAY(SELECT field FROM unnest(catalog.editable_fields) AS field ORDER BY field)
     OR EXISTS (SELECT FROM jsonb_each(p_values) WHERE jsonb_typeof(value) NOT IN ('string','null')) THEN
    RAISE EXCEPTION USING ERRCODE='22023',MESSAGE='Unexpected reference fields';
  END IF;
  SELECT jsonb_object_agg(key,nullif(btrim(value),'')) INTO clean_values FROM jsonb_each_text(p_values);
  IF EXISTS (
    SELECT FROM pg_attribute a WHERE a.attrelid=catalog.source_table AND a.attname::text=ANY(catalog.editable_fields)
      AND ((a.attnotnull AND clean_values->>a.attname::text IS NULL)
           OR (a.atttypid='varchar'::regtype AND length(clean_values->>a.attname::text)>a.atttypmod-4))
  ) THEN
    RAISE EXCEPTION USING ERRCODE='22023',MESSAGE='A required field is empty or too long';
  END IF;
  PERFORM app.check_resource_fields(p_code,p_id,current_values,clean_values);

  IF catalog.unique_code_field IS NOT NULL AND
     (current_values->>catalog.unique_code_field) IS DISTINCT FROM (clean_values->>catalog.unique_code_field) THEN
    EXECUTE format('SELECT EXISTS (SELECT FROM %s WHERE id IS DISTINCT FROM $1 AND lower(btrim(%I))=lower($2))',
                   catalog.source_table,catalog.unique_code_field)
      INTO duplicate USING p_id,clean_values->>catalog.unique_code_field;
    IF duplicate THEN
      RAISE EXCEPTION USING ERRCODE='23505',CONSTRAINT='reference_code_duplicate',MESSAGE='The code already exists';
    END IF;
  END IF;

  -- Only identifiers from the private catalog are interpolated. Values are sent as parameters.
  SELECT string_agg(format('%I',field),','),string_agg(format('v.%I',field),','),
         string_agg(format('%1$I=v.%1$I',field),',')
  INTO columns,selections,assignments FROM unnest(catalog.editable_fields) AS field;
  IF p_action='W' THEN
    EXECUTE format('INSERT INTO %s (%s) SELECT %s FROM jsonb_populate_record(NULL::%s,$1) v RETURNING id',
      catalog.source_table,columns,selections,catalog.source_table)
      INTO saved_id USING clean_values;
  ELSE
    EXECUTE format('UPDATE %s r SET %s FROM jsonb_populate_record(NULL::%s,$1) v WHERE r.id=$2 RETURNING r.id',
      catalog.source_table,assignments,catalog.source_table)
      INTO saved_id USING clean_values,p_id;
  END IF;
  RETURN saved_id;
END $$;

REVOKE ALL ON app.reference_catalogs,app.reference_rows FROM PUBLIC;
REVOKE ALL ON FUNCTION app.check_resource_fields(text,integer,jsonb,jsonb),
    app_api.list_reference(text,text),app_api.reference_options(text,text),
    app_api.change_reference(text,text,text,integer,jsonb,jsonb) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION app_api.list_reference(text,text),app_api.reference_options(text,text),
    app_api.change_reference(text,text,text,integer,jsonb,jsonb) TO schedule_bureau_client;

UPDATE app.menu_items m SET is_implemented=true WHERE EXISTS (SELECT FROM app.reference_catalogs c WHERE c.code=m.code);
RESET ROLE;
INSERT INTO app.schema_migrations(version) VALUES (9);
