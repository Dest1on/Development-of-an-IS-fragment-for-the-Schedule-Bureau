\encoding UTF8
SET LOCAL search_path=pg_catalog;
DO $$
BEGIN
  IF current_database()<>'schedule_bureau_course_dev'
     OR (SELECT max(version) FROM app.schema_migrations) IS DISTINCT FROM 12 THEN
    RAISE EXCEPTION 'Final directories require migration 012 on the development database';
  END IF;
END $$;

GRANT SELECT, INSERT, UPDATE, DELETE ON public."Контроль дисциплин",
  public."Закрепление аудиторий",public."Степени преподавателей" TO pg_database_owner;
GRANT USAGE ON SEQUENCE public."Контроль дисциплин_id_seq",public."Закрепление аудиторий_id_seq",
  public."Степени преподавателей_id_seq" TO pg_database_owner;

SET LOCAL ROLE pg_database_owner;

INSERT INTO app.reference_catalogs(code,source_table,editable_fields,faculty_scoped) VALUES
  ('reference.discipline-controls','public."Контроль дисциплин"',ARRAY['Код дисциплины','Код формы контроля'],false),
  ('reference.room-departments','public."Закрепление аудиторий"',ARRAY['Код аудитории','Код кафедры'],true),
  ('reference.teacher-degrees','public."Степени преподавателей"',ARRAY['Код преподавателя','Код степени'],true);

ALTER VIEW app.reference_rows RENAME TO academic_rows;
CREATE VIEW app.reference_rows (code,id,raw_fields,labels,faculty_id) AS
  SELECT code,id,raw_fields,labels,faculty_id FROM app.academic_rows
  UNION ALL
  SELECT 'reference.discipline-controls',a.id,to_jsonb(a),
         jsonb_build_object('Код дисциплины',d."Название",'Код формы контроля',f."Название"),NULL
  FROM public."Контроль дисциплин" a JOIN public."Дисциплина" d ON d.id=a."Код дисциплины"
  JOIN public."Форма контроля" f ON f.id=a."Код формы контроля"
  UNION ALL
  SELECT 'reference.room-departments',a.id,to_jsonb(a),
         jsonb_build_object('Код аудитории',r."Шифр аудитории",'Код кафедры',d."Название"),d."Код факультета"
  FROM public."Закрепление аудиторий" a JOIN public."Аудитория" r ON r.id=a."Код аудитории"
  JOIN public."Кафедра" d ON d.id=a."Код кафедры"
  UNION ALL
  SELECT 'reference.teacher-degrees',a.id,to_jsonb(a),
         jsonb_build_object('Код преподавателя',concat_ws(' ',t."Фамилия",t."Имя",nullif(t."Отчество",'')),
                            'Код степени',s."Название"),d."Код факультета"
  FROM public."Степени преподавателей" a JOIN public."Преподаватель" t ON t.id=a."Код преподавателя"
  JOIN public."Учёная степень" s ON s.id=a."Код степени" JOIN public."Кафедра" d ON d.id=t."Код кафедры";
REVOKE ALL ON app.reference_rows FROM PUBLIC;

ALTER FUNCTION app_api.reference_options(text,text) SET SCHEMA app;
ALTER FUNCTION app.reference_options(text,text) RENAME TO reference_options_core;
REVOKE ALL ON FUNCTION app.reference_options_core(text,text) FROM schedule_bureau_client;

CREATE FUNCTION app_api.reference_options(p_token text,p_code text)
RETURNS TABLE(field text,value text,label text)
LANGUAGE plpgsql STABLE SECURITY DEFINER
SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
DECLARE actor bigint := app.require_permission(p_token,p_code,'R');
BEGIN
  IF p_code NOT IN ('reference.discipline-controls','reference.room-departments','reference.teacher-degrees') THEN
    RETURN QUERY SELECT * FROM app.reference_options_core(p_token,p_code);
    RETURN;
  END IF;
  IF NOT EXISTS (SELECT FROM app.users WHERE user_id=actor AND role_id=1) THEN
    RAISE EXCEPTION USING ERRCODE='42501',MESSAGE='Reference options are not available';
  END IF;
  CASE p_code
    WHEN 'reference.discipline-controls' THEN
      PERFORM app.require_permission(p_token,'reference.disciplines','R');
      PERFORM app.require_permission(p_token,'reference.control-forms','R');
      RETURN QUERY SELECT 'Код дисциплины',d.id::text,d."Название"::text FROM public."Дисциплина" d
        UNION ALL SELECT 'Код формы контроля',f.id::text,f."Название"::text FROM public."Форма контроля" f
        ORDER BY 1,3,2;
    WHEN 'reference.room-departments' THEN
      PERFORM app.require_permission(p_token,'reference.rooms','R');
      PERFORM app.require_permission(p_token,'reference.departments','R');
      RETURN QUERY SELECT 'Код аудитории',r.id::text,r."Шифр аудитории"::text FROM public."Аудитория" r
        UNION ALL SELECT 'Код кафедры',d.id::text,concat(d."Название",' · ',f."Название")
        FROM public."Кафедра" d JOIN public."Факультет" f ON f.id=d."Код факультета"
        ORDER BY 1,3,2;
    WHEN 'reference.teacher-degrees' THEN
      PERFORM app.require_permission(p_token,'reference.teachers','R');
      PERFORM app.require_permission(p_token,'reference.degrees','R');
      RETURN QUERY SELECT 'Код преподавателя',t.id::text,concat_ws(' ',t."Фамилия",t."Имя",nullif(t."Отчество",''))
        FROM public."Преподаватель" t
        UNION ALL SELECT 'Код степени',s.id::text,s."Название"::text FROM public."Учёная степень" s
        ORDER BY 1,3,2;
  END CASE;
END $$;

CREATE FUNCTION app_api.list_closed_days(p_token text)
RETURNS TABLE(day date,reason text)
LANGUAGE plpgsql STABLE SECURITY DEFINER
SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
BEGIN
  PERFORM app.require_calendar_editor(p_token);
  RETURN QUERY SELECT c.day,c.reason FROM app.schedule_closed_days c ORDER BY c.day;
END $$;

CREATE FUNCTION app_api.change_closed_day(p_token text,p_day date,p_reason text,p_original text)
RETURNS void
LANGUAGE plpgsql SECURITY DEFINER
SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
BEGIN
  PERFORM app.require_calendar_editor(p_token);
  IF p_day IS NULL OR NOT isfinite(p_day) OR
     (p_reason IS NOT NULL AND length(btrim(p_reason)) NOT BETWEEN 1 AND 160) OR
     (p_original IS NULL AND p_reason IS NULL) THEN
    RAISE EXCEPTION USING ERRCODE='22023',MESSAGE='Invalid closed day';
  END IF;
  PERFORM app.lock_schedule_write();
  PERFORM app.require_calendar_editor(p_token);
  IF p_reason IS NOT NULL AND EXISTS (SELECT FROM public."Занятие" l WHERE l."Дата"=p_day) THEN
    RAISE EXCEPTION USING ERRCODE='23514',CONSTRAINT='closed_day_has_lessons',MESSAGE='Move the scheduled lessons first';
  END IF;
  IF p_original IS NULL THEN
    INSERT INTO app.schedule_closed_days(day,reason) VALUES(p_day,btrim(p_reason)) ON CONFLICT DO NOTHING;
  ELSIF p_reason IS NULL THEN
    DELETE FROM app.schedule_closed_days c WHERE c.day=p_day AND c.reason=p_original;
  ELSE
    UPDATE app.schedule_closed_days c SET reason=btrim(p_reason) WHERE c.day=p_day AND c.reason=p_original;
  END IF;
  IF NOT FOUND THEN
    RAISE EXCEPTION USING ERRCODE='40001',MESSAGE='The closed day was changed';
  END IF;
END $$;

CREATE FUNCTION app_api.document_periods(p_token text,p_code text,p_target integer)
RETURNS TABLE(kind text,label text,starts_on date,ends_on date)
LANGUAGE plpgsql STABLE SECURITY DEFINER
SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
DECLARE account app.users%ROWTYPE;
BEGIN
  SELECT u.* INTO STRICT account FROM app.users u WHERE u.user_id=app.require_permission(p_token,p_code,'R');
  IF NOT EXISTS (SELECT FROM app_api.document_targets(p_token,p_code) d WHERE d.id=p_target) THEN
    RAISE EXCEPTION USING ERRCODE='42501',MESSAGE='Report target is outside the permitted scope';
  END IF;
  RETURN QUERY WITH available AS (
    SELECT t.* FROM app.schedule_terms t WHERE EXISTS (
      SELECT FROM public."Учебная группа" g WHERE g."Год набора"=t.cohort AND CASE p_code
        WHEN 'documents.group' THEN g.id=p_target
        WHEN 'documents.faculty' THEN app.group_faculty(g.id)=p_target
        ELSE (account.role_id IN (1,4) OR app.group_faculty(g.id)=account.faculty_id) AND EXISTS (
          SELECT FROM public."Участие групп в занятиях" a JOIN public."Проведение занятий" j USING ("Код занятия")
          WHERE a."Код группы"=g.id AND j."Код преподавателя"=p_target
        )
      END
    )
  )
  SELECT 'term',concat(t.cohort,' · ',t.semester,' семестр'),t.starts_on,t.ends_before-1 FROM available t
  UNION ALL
  SELECT 'year',concat(t.cohort,' · ',(t.semester+1)/2,' курс'),min(t.starts_on),max(t.ends_before)-1
  FROM available t GROUP BY t.cohort,(t.semester+1)/2 HAVING count(*)=2
  ORDER BY 3 DESC,1,2;
END $$;

REVOKE ALL ON FUNCTION app_api.reference_options(text,text),app_api.list_closed_days(text),
  app_api.change_closed_day(text,date,text,text),app_api.document_periods(text,text,integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION app_api.reference_options(text,text),app_api.list_closed_days(text),
  app_api.change_closed_day(text,date,text,text),app_api.document_periods(text,text,integer) TO schedule_bureau_client;

UPDATE app.menu_items SET is_implemented=true WHERE code IN ('reference.discipline-controls',
  'reference.room-departments','reference.teacher-degrees','account.settings','help.about','help.guide');
RESET ROLE;
INSERT INTO app.schema_migrations(version) VALUES (13);
