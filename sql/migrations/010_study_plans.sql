\encoding UTF8
SET LOCAL search_path=pg_catalog;
DO $$
BEGIN
  IF current_database()<>'schedule_bureau_course_dev'
     OR (SELECT array_agg(version ORDER BY version) FROM app.schema_migrations)
        IS DISTINCT FROM ARRAY[1,2,3,4,5,6,7,8,9] THEN
    RAISE EXCEPTION 'Study plans require migration 009 on the development database';
  END IF;
END $$;

GRANT SELECT, INSERT, UPDATE, DELETE ON public."Учебный план",public."Обучение групп" TO pg_database_owner;
GRANT USAGE ON SEQUENCE public."Учебный план_id_seq",public."Обучение групп_id_seq" TO pg_database_owner;

SET LOCAL ROLE pg_database_owner;

ALTER TABLE app.reference_catalogs ADD COLUMN faculty_scoped boolean NOT NULL DEFAULT false;
UPDATE app.reference_catalogs SET faculty_scoped=true WHERE code IN ('reference.groups','reference.teachers');
INSERT INTO app.reference_catalogs(code,source_table,editable_fields,faculty_scoped) VALUES
  ('reference.study-plans','public."Учебный план"',
    ARRAY['Код специальности','Код дисциплины','Вид занятия','Год набора','Курс','Семестр','Количество часов'],true),
  ('reference.group-plans','public."Обучение групп"',ARRAY['Код группы','Код плана'],true);

CREATE VIEW app.study_plan_labels AS
  SELECT p.id,s."Код факультета" AS faculty_id,
         concat(d."Название",' · ',s."Шифр",' · ',p."Вид занятия",' · ',
                p."Год набора",' г. · семестр ',p."Семестр") AS label
  FROM public."Учебный план" p JOIN public."Специальность" s ON s.id=p."Код специальности"
  JOIN public."Дисциплина" d ON d.id=p."Код дисциплины";

ALTER VIEW app.reference_rows RENAME TO resource_rows;
CREATE VIEW app.reference_rows (code,id,raw_fields,labels,faculty_id) AS
  SELECT code,id,raw_fields,labels,faculty_id FROM app.resource_rows
  UNION ALL
  SELECT 'reference.study-plans',p.id,to_jsonb(p),
         jsonb_build_object('Код специальности',concat(s."Шифр",' · ',s."Название"),'Код дисциплины',d."Название"),
         s."Код факультета"
  FROM public."Учебный план" p JOIN public."Специальность" s ON s.id=p."Код специальности"
  JOIN public."Дисциплина" d ON d.id=p."Код дисциплины"
  UNION ALL
  SELECT 'reference.group-plans',a.id,to_jsonb(a),
         jsonb_build_object('Код группы',g."Шифр группы",'Код плана',p.label),
         CASE WHEN app.group_faculty(a."Код группы")=p.faculty_id THEN p.faculty_id END
  FROM public."Обучение групп" a JOIN app.study_plan_labels p ON p.id=a."Код плана"
  JOIN public."Учебная группа" g ON g.id=a."Код группы";
REVOKE ALL ON app.reference_rows,app.study_plan_labels FROM PUBLIC;

CREATE OR REPLACE FUNCTION app_api.list_reference(p_token text,p_code text)
RETURNS TABLE(id integer,row_values jsonb,labels jsonb)
LANGUAGE plpgsql STABLE SECURITY DEFINER
SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
DECLARE
  actor app.users%ROWTYPE;
  catalog app.reference_catalogs%ROWTYPE;
BEGIN
  SELECT u.* INTO STRICT actor FROM app.users u WHERE u.user_id=app.require_permission(p_token,p_code,'R');
  SELECT * INTO catalog FROM app.reference_catalogs c WHERE c.code=p_code;
  IF NOT FOUND THEN
    RAISE EXCEPTION USING ERRCODE='22023',MESSAGE='Unknown reference catalog';
  END IF;

  RETURN QUERY
  SELECT r.id,
         (SELECT jsonb_object_agg(field,r.raw_fields->>field) FROM unnest(catalog.editable_fields) AS field),
         r.labels
  FROM app.reference_rows r
  WHERE r.code=p_code AND CASE
    WHEN actor.role_id=1 THEN true
    WHEN actor.role_id IN (2,3) THEN NOT catalog.faculty_scoped OR r.faculty_id=actor.faculty_id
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

CREATE OR REPLACE FUNCTION app_api.reference_options(p_token text,p_code text)
RETURNS TABLE(field text,value text,label text)
LANGUAGE plpgsql STABLE SECURITY DEFINER
SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
DECLARE actor_id bigint := app.require_permission(p_token,p_code,'R');
BEGIN
  IF NOT EXISTS (SELECT FROM app.users WHERE user_id=actor_id AND role_id=1)
     OR p_code NOT IN ('reference.teachers','reference.study-plans','reference.group-plans') THEN
    RAISE EXCEPTION USING ERRCODE='42501',MESSAGE='Reference options are not available';
  END IF;
  CASE p_code
    WHEN 'reference.teachers' THEN
      PERFORM app.require_permission(p_token,'reference.departments','R');
      PERFORM app.require_permission(p_token,'reference.positions','R');
      RETURN QUERY
        SELECT 'Код кафедры',d.id::text,concat(d."Название",' · ',f."Название")
        FROM public."Кафедра" d JOIN public."Факультет" f ON f.id=d."Код факультета"
        UNION ALL SELECT 'Код должности',p.id::text,p."Название"::text FROM public."Должность" p
        UNION ALL SELECT 'Учёное звание',t::text,t::text FROM unnest(enum_range(NULL::public."учёное_звание")) AS t
        ORDER BY 1,3,2;
    WHEN 'reference.study-plans' THEN
      PERFORM app.require_permission(p_token,'reference.specialties','R');
      PERFORM app.require_permission(p_token,'reference.disciplines','R');
      RETURN QUERY
        SELECT 'Код специальности',s.id::text,concat(s."Шифр",' · ',s."Название",' · ',f."Название")
        FROM public."Специальность" s JOIN public."Факультет" f ON f.id=s."Код факультета"
        UNION ALL SELECT 'Код дисциплины',d.id::text,d."Название"::text FROM public."Дисциплина" d
        UNION ALL SELECT 'Вид занятия',k::text,k::text FROM unnest(enum_range(NULL::public."вид_занятия")) AS k
        ORDER BY 1,3,2;
    WHEN 'reference.group-plans' THEN
      PERFORM app.require_permission(p_token,'reference.groups','R');
      PERFORM app.require_permission(p_token,'reference.study-plans','R');
      RETURN QUERY
        SELECT 'Код группы',g.id::text,concat(g."Шифр группы",' · ',g."Год набора",' г.')
        FROM public."Учебная группа" g
        UNION ALL SELECT 'Код плана',p.id::text,p.label FROM app.study_plan_labels p
        ORDER BY 1,3,2;
  END CASE;
END $$;

ALTER FUNCTION app_api.change_reference(text,text,text,integer,jsonb,jsonb) SET SCHEMA app;
ALTER FUNCTION app.change_reference(text,text,text,integer,jsonb,jsonb) RENAME TO change_reference_core;
REVOKE ALL ON FUNCTION app.change_reference_core(text,text,text,integer,jsonb,jsonb) FROM schedule_bureau_client;

CREATE FUNCTION app_api.change_reference(
    p_token text,p_code text,p_action text,p_id integer,p_original jsonb,p_values jsonb)
RETURNS integer
LANGUAGE plpgsql SECURITY DEFINER
SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
DECLARE
  actor_id bigint;
  saved_id integer;
  old_link public."Обучение групп"%ROWTYPE;
  new_link public."Обучение групп"%ROWTYPE;
  old_faculty integer;
BEGIN
  IF p_code NOT IN ('reference.study-plans','reference.group-plans') THEN
    RETURN app.change_reference_core(p_token,p_code,p_action,p_id,p_original,p_values);
  END IF;
  actor_id := app.require_permission(p_token,p_code,p_action);
  IF NOT EXISTS (SELECT FROM app.users WHERE user_id=actor_id AND role_id=1) THEN
    RAISE EXCEPTION USING ERRCODE='42501',MESSAGE='Reference changes require an administrator';
  END IF;
  PERFORM app.lock_schedule_write();

  IF p_code='reference.study-plans' THEN
    IF p_action='E' AND (p_original-ARRAY['Курс','Количество часов'])
         IS DISTINCT FROM (p_values-ARRAY['Курс','Количество часов'])
       AND EXISTS (SELECT FROM public."Обучение групп" a WHERE a."Код плана"=p_id) THEN
      RAISE EXCEPTION USING ERRCODE='23514',CONSTRAINT='linked_study_plan',
        MESSAGE='Only course and hours can be edited in a plan assigned to groups';
    END IF;
    saved_id := app.change_reference_core(p_token,p_code,p_action,p_id,p_original,p_values);
    IF p_action<>'D' AND EXISTS (SELECT FROM public."Учебный план" p WHERE p.id=saved_id AND p."Год набора" NOT BETWEEN 1 AND 9999) THEN
      RAISE EXCEPTION USING ERRCODE='22023',MESSAGE='Invalid enrollment year';
    END IF;
    RETURN saved_id;
  END IF;

  IF p_id IS NOT NULL THEN
    SELECT * INTO old_link FROM public."Обучение групп" WHERE id=p_id;
    old_faculty := app.group_faculty(old_link."Код группы");
  END IF;
  saved_id := app.change_reference_core(p_token,p_code,p_action,p_id,p_original,p_values);
  IF p_action<>'D' THEN
    SELECT * INTO STRICT new_link FROM public."Обучение групп" WHERE id=saved_id;
    IF EXISTS (
      SELECT FROM public."Учебная группа" g,public."Учебный план" p
      WHERE g.id=new_link."Код группы" AND p.id=new_link."Код плана" AND g."Год набора"<>p."Год набора"
    ) THEN
      RAISE EXCEPTION USING ERRCODE='23514',CONSTRAINT='reference_group_plan_year',
        MESSAGE='Enrollment year conflicts with the assigned study plan';
    END IF;
    IF app.group_faculty(new_link."Код группы") IS NULL THEN
      RAISE EXCEPTION USING ERRCODE='23514',CONSTRAINT='reference_group_plan_faculty',
        MESSAGE='A group must be linked to plans of one faculty';
    END IF;
  END IF;
  IF old_link.id IS NOT NULL AND
     (old_link."Код группы",old_link."Код плана") IS DISTINCT FROM (new_link."Код группы",new_link."Код плана") THEN
    IF EXISTS (
      SELECT FROM public."Участие групп в занятиях" g
      JOIN public."Занятие" l ON l.id=g."Код занятия"
      JOIN public."Учебный план" p ON p.id=old_link."Код плана"
      WHERE g."Код группы"=old_link."Код группы" AND (
        (old_faculty IS NOT NULL AND app.group_faculty(g."Код группы") IS DISTINCT FROM old_faculty)
        OR ((p."Код дисциплины",p."Вид занятия")=(l."Код дисциплины",l."Вид занятия") AND NOT EXISTS (
          SELECT FROM public."Обучение групп" la JOIN public."Учебный план" cp ON cp.id=la."Код плана"
          WHERE la."Код группы"=g."Код группы" AND
            (cp."Год набора",cp."Семестр",cp."Код дисциплины",cp."Вид занятия")=
            (p."Год набора",p."Семестр",p."Код дисциплины",p."Вид занятия")
        ))
      )
    ) THEN
      RAISE EXCEPTION USING ERRCODE='23514',CONSTRAINT='scheduled_study_plan',
        MESSAGE='This plan assignment is used by existing lessons';
    END IF;
  END IF;
  RETURN saved_id;
END $$;

REVOKE ALL ON FUNCTION app_api.change_reference(text,text,text,integer,jsonb,jsonb) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION app_api.change_reference(text,text,text,integer,jsonb,jsonb) TO schedule_bureau_client;
UPDATE app.menu_items SET is_implemented=true WHERE code IN ('reference.study-plans','reference.group-plans');
RESET ROLE;
INSERT INTO app.schema_migrations(version) VALUES (10);
