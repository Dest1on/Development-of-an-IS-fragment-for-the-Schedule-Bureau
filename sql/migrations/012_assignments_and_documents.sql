\encoding UTF8
SET LOCAL search_path=pg_catalog;
DO $$
BEGIN
  IF current_database()<>'schedule_bureau_course_dev'
     OR (SELECT array_agg(version ORDER BY version) FROM app.schema_migrations)
        IS DISTINCT FROM ARRAY[1,2,3,4,5,6,7,8,9,10,11] THEN
    RAISE EXCEPTION 'Assignments and documents require migration 011 on the development database';
  END IF;
END $$;

SET LOCAL ROLE pg_database_owner;

UPDATE app.menu_items SET is_implemented=true WHERE code IN ('documents.group','documents.faculty','documents.teacher');
INSERT INTO app.menu_items(code,parent_id,caption,sort_order,target_kind,module_dll,entry_point,is_implemented)
SELECT 'documents.sql',menu_id,'SQL-запрос',50,'module','ScheduleBureau.Documents.dll','QueryPage',true
FROM app.menu_items WHERE code='documents';
INSERT INTO app.role_menu_permissions(role_id,menu_id,can_read,can_create,can_edit,can_delete)
SELECT r.role_id,m.menu_id,true,true,false,false
FROM app.roles r CROSS JOIN app.menu_items m WHERE m.code='documents.sql';

CREATE FUNCTION app_api.list_lesson_assignments(p_token text,p_code text,p_from date,p_to date)
RETURNS TABLE(id integer,revision bigint,day date,starts_at time,ends_at time,kind text,
    room_id integer,room text,discipline_id integer,discipline text,
    group_ids integer[],group_names text,teacher_ids integer[],teacher_names text,editable boolean,
    assignee_id integer,assignee_name text)
LANGUAGE plpgsql STABLE SECURITY DEFINER
SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
BEGIN
  IF p_code IS NULL OR p_code NOT IN ('schedule.groups','schedule.teachers') THEN
    RAISE EXCEPTION USING ERRCODE='22023',MESSAGE='Unknown assignment type';
  END IF;
  PERFORM app.require_permission(p_token,p_code,'R');
  RETURN QUERY
  SELECT l.*,a.id,a.name
  FROM app_api.list_lessons(p_token,p_from,p_to) l
  CROSS JOIN LATERAL (
    SELECT g.id,g."Шифр группы"::text AS name
    FROM public."Учебная группа" g WHERE p_code='schedule.groups' AND g.id=ANY(l.group_ids)
    UNION ALL
    SELECT t.id,concat_ws(' ',t."Фамилия",t."Имя",nullif(t."Отчество",''))
    FROM public."Преподаватель" t WHERE p_code='schedule.teachers' AND t.id=ANY(l.teacher_ids)
  ) a
  ORDER BY a.name,l.day,l.starts_at,l.id,a.id;
END $$;

CREATE FUNCTION app_api.document_targets(p_token text,p_code text)
RETURNS TABLE(id integer,label text)
LANGUAGE plpgsql STABLE SECURITY DEFINER
SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
DECLARE account app.users%ROWTYPE;
BEGIN
  IF p_code IS NULL OR p_code NOT IN ('documents.group','documents.faculty','documents.teacher') THEN
    RAISE EXCEPTION USING ERRCODE='22023',MESSAGE='Unknown document template';
  END IF;
  SELECT u.* INTO STRICT account FROM app.users u WHERE u.user_id=app.require_permission(p_token,p_code,'R');
  CASE p_code
    WHEN 'documents.group' THEN
      RETURN QUERY SELECT g.id,g."Шифр группы"::text FROM public."Учебная группа" g
      WHERE account.role_id=1
         OR (account.role_id IN (2,3) AND app.group_faculty(g.id)=account.faculty_id)
         OR (account.role_id=4 AND EXISTS (
           SELECT FROM public."Участие групп в занятиях" a
           JOIN public."Проведение занятий" t USING ("Код занятия")
           WHERE a."Код группы"=g.id AND t."Код преподавателя"=account.teacher_id
         ))
      ORDER BY g."Шифр группы",g.id;
    WHEN 'documents.faculty' THEN
      RETURN QUERY SELECT f.id,f."Название"::text FROM public."Факультет" f
      WHERE account.role_id=1 OR f.id=account.faculty_id ORDER BY f."Название",f.id;
    WHEN 'documents.teacher' THEN
      RETURN QUERY SELECT t.id,concat_ws(' ',t."Фамилия",t."Имя",nullif(t."Отчество",''))
      FROM public."Преподаватель" t JOIN public."Кафедра" d ON d.id=t."Код кафедры"
      WHERE account.role_id=1 OR (account.role_id IN (2,3) AND d."Код факультета"=account.faculty_id)
         OR t.id=account.teacher_id
      ORDER BY t."Фамилия",t."Имя",t.id;
  END CASE;
END $$;

CREATE FUNCTION app_api.document_schedule(p_token text,p_code text,p_target integer,p_from date,p_to date)
RETURNS TABLE(day date,starts_at time,ends_at time,discipline text,kind text,room text,group_names text,teacher_names text)
LANGUAGE plpgsql STABLE SECURITY DEFINER
SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
DECLARE account app.users%ROWTYPE;
BEGIN
  SELECT u.* INTO STRICT account FROM app.users u WHERE u.user_id=app.require_permission(p_token,p_code,'R');
  IF NOT EXISTS (SELECT FROM app_api.document_targets(p_token,p_code) d WHERE d.id=p_target) THEN
    RAISE EXCEPTION USING ERRCODE='42501',MESSAGE='The selected report target is outside the permitted scope';
  END IF;
  IF (p_from IS NOT NULL AND NOT isfinite(p_from)) OR (p_to IS NOT NULL AND NOT isfinite(p_to))
     OR p_from>p_to THEN
    RAISE EXCEPTION USING ERRCODE='22023',MESSAGE='Invalid document period';
  END IF;
  RETURN QUERY
  SELECT l."Дата",l."Время начала",l."Время окончания",d."Название"::text,l."Вид занятия"::text,r."Шифр аудитории"::text,
         coalesce(g.names,''),coalesce(t.names,'')
  FROM public."Занятие" l
  JOIN public."Дисциплина" d ON d.id=l."Код дисциплины"
  JOIN public."Аудитория" r ON r.id=l."Код аудитории"
  CROSS JOIN LATERAL (
    SELECT count(*) AS amount,string_agg(g."Шифр группы"::text,', ' ORDER BY g."Шифр группы",g.id) AS names
    FROM public."Участие групп в занятиях" a JOIN public."Учебная группа" g ON g.id=a."Код группы"
    WHERE a."Код занятия"=l.id AND CASE p_code
      WHEN 'documents.group' THEN g.id=p_target
      WHEN 'documents.faculty' THEN app.group_faculty(g.id)=p_target
      ELSE account.role_id IN (1,4) OR app.group_faculty(g.id)=account.faculty_id
    END
  ) g
  CROSS JOIN LATERAL (
    SELECT count(*) AS amount,string_agg(concat_ws(' ',t."Фамилия",t."Имя",nullif(t."Отчество",'')),', '
           ORDER BY t."Фамилия",t."Имя",t.id) AS names
    FROM public."Проведение занятий" a JOIN public."Преподаватель" t ON t.id=a."Код преподавателя"
    WHERE a."Код занятия"=l.id AND (p_code<>'documents.teacher' OR t.id=p_target)
  ) t
  WHERE (p_from IS NULL OR l."Дата">=p_from) AND (p_to IS NULL OR l."Дата"<=p_to)
    AND CASE WHEN p_code='documents.teacher' THEN t.amount>0 AND (account.role_id IN (1,4) OR g.amount>0)
             ELSE g.amount>0 END
  ORDER BY l."Дата",l."Время начала",l.id;
END $$;

CREATE FUNCTION app_api.document_sql_rows(p_token text)
RETURNS TABLE(дата date,начало time,конец time,дисциплина text,вид text,аудитория text,группы text,преподаватели text)
LANGUAGE plpgsql STABLE SECURITY DEFINER
SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
BEGIN
  PERFORM app.require_permission(p_token,'documents.sql','R');
  RETURN QUERY SELECT l.day,l.starts_at,l.ends_at,l.discipline,l.kind,l.room,l.group_names,l.teacher_names
  FROM app_api.list_lessons(p_token,NULL,NULL) l;
END $$;

CREATE FUNCTION app_api.authorize_document_export(p_token text,p_code text)
RETURNS void
LANGUAGE plpgsql STABLE SECURITY DEFINER
SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
BEGIN
  IF p_code IS NULL OR p_code NOT IN ('documents.group','documents.faculty','documents.teacher','documents.sql') THEN
    RAISE EXCEPTION USING ERRCODE='22023',MESSAGE='Unknown document export type';
  END IF;
  PERFORM app.require_permission(p_token,p_code,'R');
  PERFORM app.require_permission(p_token,p_code,'W');
END $$;

REVOKE ALL ON FUNCTION app_api.list_lesson_assignments(text,text,date,date),
    app_api.document_targets(text,text),app_api.document_schedule(text,text,integer,date,date),
    app_api.document_sql_rows(text),app_api.authorize_document_export(text,text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION app_api.list_lesson_assignments(text,text,date,date),
    app_api.document_targets(text,text),app_api.document_schedule(text,text,integer,date,date),
    app_api.document_sql_rows(text),app_api.authorize_document_export(text,text) TO schedule_bureau_client;

RESET ROLE;
INSERT INTO app.schema_migrations(version) VALUES (12);
