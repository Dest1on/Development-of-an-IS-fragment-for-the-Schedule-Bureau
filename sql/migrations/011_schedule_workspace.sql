\encoding UTF8
SET LOCAL search_path=pg_catalog;
DO $$
BEGIN
  IF current_database()<>'schedule_bureau_course_dev'
     OR (SELECT array_agg(version ORDER BY version) FROM app.schema_migrations)
        IS DISTINCT FROM ARRAY[1,2,3,4,5,6,7,8,9,10] THEN
    RAISE EXCEPTION 'Schedule workspace requires migration 010 on the development database';
  END IF;
END $$;

GRANT DELETE ON public."Занятие" TO pg_database_owner;
SET LOCAL ROLE pg_database_owner;

CREATE FUNCTION app_api.list_lessons(p_token text,p_from date,p_to date)
RETURNS TABLE(id integer,revision bigint,day date,starts_at time,ends_at time,kind text,
    room_id integer,room text,discipline_id integer,discipline text,
    group_ids integer[],group_names text,teacher_ids integer[],teacher_names text,editable boolean)
LANGUAGE plpgsql STABLE SECURITY DEFINER
SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
DECLARE
  account app.users%ROWTYPE;
  show_groups boolean;
  show_teachers boolean;
BEGIN
  SELECT u.* INTO STRICT account FROM app.users u
  WHERE u.user_id=app.require_permission(p_token,'schedule.lessons','R');
  IF (p_from IS NOT NULL AND NOT isfinite(p_from)) OR (p_to IS NOT NULL AND NOT isfinite(p_to))
     OR p_from>p_to THEN
    RAISE EXCEPTION USING ERRCODE='22023',MESSAGE='Invalid schedule period';
  END IF;
  SELECT coalesce(bool_or(m.code='schedule.groups' AND p.can_read),false),
         coalesce(bool_or(m.code='schedule.teachers' AND p.can_read),false)
  INTO show_groups,show_teachers
  FROM app.user_effective_menu_permissions p JOIN app.menu_items m USING (menu_id)
  WHERE p.user_id=account.user_id AND m.code IN ('schedule.groups','schedule.teachers');

  RETURN QUERY
  SELECT l.id,l."Версия",l."Дата",l."Время начала",l."Время окончания",l."Вид занятия"::text,
         r.id,r."Шифр аудитории"::text,d.id,d."Название"::text,
         coalesce(g.ids,ARRAY[]::integer[]),coalesce(g.names,''),
         coalesce(t.ids,ARRAY[]::integer[]),coalesce(t.names,''),
         show_groups AND show_teachers AND
           (account.role_id=1 OR (account.role_id=2 AND g.visible_count=g.total_count))
  FROM public."Занятие" l
  JOIN public."Аудитория" r ON r.id=l."Код аудитории"
  JOIN public."Дисциплина" d ON d.id=l."Код дисциплины"
  CROSS JOIN LATERAL (
    SELECT count(*) AS total_count,count(*) FILTER (WHERE g.allowed) AS visible_count,
           array_agg(g.id ORDER BY g.code,g.id) FILTER (WHERE g.allowed AND show_groups) AS ids,
           string_agg(g.code,', ' ORDER BY g.code,g.id) FILTER (WHERE g.allowed AND show_groups) AS names
    FROM (
      SELECT g.id,g."Шифр группы" AS code,
             (account.role_id IN (1,4) OR app.group_faculty(g.id)=account.faculty_id) AS allowed
      FROM public."Участие групп в занятиях" a JOIN public."Учебная группа" g ON g.id=a."Код группы"
      WHERE a."Код занятия"=l.id
    ) g
  ) g
  CROSS JOIN LATERAL (
    SELECT coalesce(bool_or(t.id=account.teacher_id),false) AS own_lesson,
           array_agg(t.id ORDER BY t.name,t.id)
             FILTER (WHERE show_teachers AND (account.role_id<>4 OR t.id=account.teacher_id)) AS ids,
           string_agg(t.name,', ' ORDER BY t.name,t.id)
             FILTER (WHERE show_teachers AND (account.role_id<>4 OR t.id=account.teacher_id)) AS names
    FROM (
      SELECT t.id,concat_ws(' ',t."Фамилия",t."Имя",nullif(t."Отчество",'')) AS name
      FROM public."Проведение занятий" a JOIN public."Преподаватель" t ON t.id=a."Код преподавателя"
      WHERE a."Код занятия"=l.id
    ) t
  ) t
  WHERE (p_from IS NULL OR l."Дата">=p_from) AND (p_to IS NULL OR l."Дата"<=p_to)
    AND (account.role_id=1 OR (account.role_id IN (2,3) AND g.visible_count>0)
         OR (account.role_id=4 AND t.own_lesson))
  ORDER BY l."Дата",l."Время начала",l.id;
END $$;

CREATE FUNCTION app_api.lesson_options(p_token text)
RETURNS TABLE(field text,value text,label text)
LANGUAGE plpgsql STABLE SECURITY DEFINER
SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
DECLARE account app.users%ROWTYPE;
BEGIN
  SELECT u.* INTO STRICT account FROM app.users u
  WHERE u.user_id=app.require_permission(p_token,'schedule.lessons','R');
  IF account.role_id NOT IN (1,2) OR NOT EXISTS (
    SELECT FROM app.user_effective_menu_permissions p JOIN app.menu_items m USING (menu_id)
    WHERE p.user_id=account.user_id AND m.code='schedule.lessons' AND (p.can_create OR p.can_edit)
  ) THEN
    RAISE EXCEPTION USING ERRCODE='42501',MESSAGE='Schedule editor permission is required';
  END IF;
  RETURN QUERY
    SELECT 'group',g.id::text,concat(g."Шифр группы",' · ',g."Количество студентов",' чел.')
    FROM public."Учебная группа" g WHERE account.role_id=1 OR app.group_faculty(g.id)=account.faculty_id
    UNION ALL SELECT 'teacher',t.id::text,concat_ws(' ',t."Фамилия",t."Имя",nullif(t."Отчество",''))
      FROM public."Преподаватель" t
    UNION ALL SELECT 'room',r.id::text,concat(r."Шифр аудитории",' · ',r."Количество посадочных мест",' мест')
      FROM public."Аудитория" r
    UNION ALL SELECT 'discipline',d.id::text,d."Название"::text FROM public."Дисциплина" d
    UNION ALL SELECT 'kind',k::text,k::text FROM unnest(enum_range(NULL::public."вид_занятия")) AS k
    ORDER BY 1,3,2;
END $$;

CREATE FUNCTION app_api.delete_lesson(p_token text,p_id integer,p_revision bigint)
RETURNS void
LANGUAGE plpgsql SECURITY DEFINER
SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
DECLARE actor bigint;
BEGIN
  PERFORM app.lock_schedule_write();
  actor := app.require_permission(p_token,'schedule.lessons','D');
  IF NOT EXISTS (SELECT FROM app.users WHERE user_id=actor AND role_id=1) THEN
    RAISE EXCEPTION USING ERRCODE='42501',MESSAGE='Lesson deletion requires an administrator';
  END IF;
  PERFORM app.require_permission(p_token,'schedule.groups','D');
  PERFORM app.require_permission(p_token,'schedule.teachers','D');
  PERFORM 1 FROM public."Занятие" WHERE id=p_id AND "Версия"=p_revision FOR UPDATE;
  IF NOT FOUND THEN
    RAISE EXCEPTION USING ERRCODE='40001',MESSAGE='Lesson was changed; reload before deleting';
  END IF;
  DELETE FROM public."Участие групп в занятиях" WHERE "Код занятия"=p_id;
  DELETE FROM public."Проведение занятий" WHERE "Код занятия"=p_id;
  DELETE FROM public."Занятие" WHERE id=p_id;
END $$;

CREATE FUNCTION app.require_calendar_editor(p_token text)
RETURNS void
LANGUAGE plpgsql STABLE SET search_path=pg_catalog,pg_temp
AS $$
DECLARE actor bigint := app.require_permission(p_token,'schedule.lessons','W');
BEGIN
  IF NOT EXISTS (SELECT FROM app.users WHERE user_id=actor AND role_id=1) THEN
    RAISE EXCEPTION USING ERRCODE='42501',MESSAGE='Calendar editing requires an administrator';
  END IF;
END $$;

CREATE FUNCTION app_api.list_schedule_terms(p_token text)
RETURNS TABLE(cohort integer,semester integer,starts_on date,ends_before date)
LANGUAGE plpgsql STABLE SECURITY DEFINER
SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
BEGIN
  PERFORM app.require_calendar_editor(p_token);
  RETURN QUERY SELECT t.cohort::integer,t.semester::integer,t.starts_on,t.ends_before
  FROM app.schedule_terms t ORDER BY t.cohort DESC,t.semester;
END $$;

CREATE FUNCTION app_api.save_schedule_term(p_token text,p_cohort integer,p_semester integer,
  p_starts date,p_ends_before date,p_old_start date,p_old_end date)
RETURNS void
LANGUAGE plpgsql SECURITY DEFINER
SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
BEGIN
  PERFORM app.require_calendar_editor(p_token);
  IF p_cohort IS NULL OR p_cohort NOT BETWEEN 1 AND 9999 OR p_semester IS NULL OR p_semester NOT BETWEEN 1 AND 12
     OR p_starts IS NULL OR NOT isfinite(p_starts) OR p_ends_before IS NULL OR NOT isfinite(p_ends_before)
     OR p_starts>=p_ends_before OR (p_old_start IS NULL)<>(p_old_end IS NULL) THEN
    RAISE EXCEPTION USING ERRCODE='22023',MESSAGE='Invalid term dates or year';
  END IF;
  PERFORM app.lock_schedule_write();
  PERFORM app.require_calendar_editor(p_token);
  IF EXISTS (
    SELECT FROM app.schedule_terms t WHERE t.cohort=p_cohort AND t.semester<>p_semester
      AND t.starts_on<p_ends_before AND p_starts<t.ends_before
  ) THEN
    RAISE EXCEPTION USING ERRCODE='23P01',MESSAGE='The term overlaps another semester of this enrollment year';
  END IF;
  IF p_old_start IS NOT NULL AND EXISTS (
    SELECT FROM public."Занятие" l
    JOIN public."Участие групп в занятиях" a ON a."Код занятия"=l.id
    JOIN public."Обучение групп" b ON b."Код группы"=a."Код группы"
    JOIN public."Учебный план" p ON p.id=b."Код плана" AND
         (p."Код дисциплины",p."Вид занятия")=(l."Код дисциплины",l."Вид занятия")
    WHERE p."Год набора"=p_cohort AND p."Семестр"=p_semester
      AND l."Дата">=p_old_start AND l."Дата"<p_old_end
      AND (l."Дата"<p_starts OR l."Дата">=p_ends_before)
  ) THEN
    RAISE EXCEPTION USING ERRCODE='23514',CONSTRAINT='term_has_lessons',
      MESSAGE='The updated dates would exclude scheduled lessons';
  END IF;
  IF p_old_start IS NULL THEN
    INSERT INTO app.schedule_terms(cohort,semester,starts_on,ends_before)
    VALUES (p_cohort,p_semester,p_starts,p_ends_before) ON CONFLICT DO NOTHING;
  ELSE
    UPDATE app.schedule_terms t SET starts_on=p_starts,ends_before=p_ends_before
    WHERE t.cohort=p_cohort AND t.semester=p_semester AND t.starts_on=p_old_start AND t.ends_before=p_old_end;
  END IF;
  IF NOT FOUND THEN
    RAISE EXCEPTION USING ERRCODE='40001',MESSAGE='The term was changed; reload the calendar';
  END IF;
END $$;

REVOKE ALL ON FUNCTION app.require_calendar_editor(text),app_api.list_lessons(text,date,date),
    app_api.lesson_options(text),app_api.delete_lesson(text,integer,bigint),app_api.list_schedule_terms(text),
    app_api.save_schedule_term(text,integer,integer,date,date,date,date) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION app_api.list_lessons(text,date,date),app_api.lesson_options(text),
    app_api.delete_lesson(text,integer,bigint),app_api.list_schedule_terms(text),
    app_api.save_schedule_term(text,integer,integer,date,date,date,date) TO schedule_bureau_client;

UPDATE app.menu_items SET is_implemented=true WHERE code IN ('schedule.lessons','schedule.groups','schedule.teachers');
RESET ROLE;
INSERT INTO app.schema_migrations(version) VALUES (11);
