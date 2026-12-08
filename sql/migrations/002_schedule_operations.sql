\encoding UTF8
SET LOCAL search_path = pg_catalog;
DO $$
BEGIN
  IF current_database() <> 'schedule_bureau_course_dev' THEN
    RAISE EXCEPTION 'Migration requires schedule_bureau_course_dev';
  END IF;
END $$;

DROP TRIGGER trg_group_daily_limit ON public."Участие групп в занятиях";
REVOKE INSERT,UPDATE,DELETE,TRUNCATE ON public."Занятие",
  public."Участие групп в занятиях",public."Проведение занятий" FROM PUBLIC, chief, inspector;
REVOKE EXECUTE ON PROCEDURE public.make_week_schedule(text,date) FROM PUBLIC;

SET LOCAL ROLE pg_database_owner;
CREATE FUNCTION app.require_schedule_api() RETURNS trigger
LANGUAGE plpgsql SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
  IF current_user <> 'pg_database_owner' THEN
    RAISE EXCEPTION USING ERRCODE='42501', MESSAGE='Schedule changes must use the server API';
  END IF;
  RETURN NULL;
END $$;

CREATE FUNCTION app.pair_cost(kind public."вид_занятия", starts_at time, ends_at time) RETURNS integer
LANGUAGE sql IMMUTABLE STRICT SET search_path = pg_catalog, pg_temp
RETURN CASE kind
  WHEN 'лекция' THEN 1
  WHEN 'семинар' THEN 1
  WHEN 'лабораторная работа' THEN 2
  ELSE ceil(extract(epoch FROM (ends_at-starts_at))/5700)::integer
END;

CREATE FUNCTION app.group_faculty(group_id integer) RETURNS integer
LANGUAGE sql STABLE STRICT SET search_path = pg_catalog, pg_temp
RETURN (
  SELECT CASE WHEN count(DISTINCT s."Код факультета")=1 THEN min(s."Код факультета") END
  FROM public."Обучение групп" a JOIN public."Учебный план" p ON p.id=a."Код плана"
  JOIN public."Специальность" s ON s.id=p."Код специальности"
  WHERE a."Код группы"=group_id
);

CREATE FUNCTION app_api.list_faculties() RETURNS TABLE(id integer,name varchar)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp
AS $$ SELECT f.id, f."Название" FROM public."Факультет" f $$;

CREATE FUNCTION app_api.save_lesson(
  p_id integer, p_expected_revision bigint, p_day date, p_start time, p_end time,
  p_kind public."вид_занятия", p_room integer, p_discipline integer,
  p_groups integer[], p_teachers integer[]
) RETURNS TABLE(lesson_id integer, revision bigint)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
  previous public."Занятие"%ROWTYPE;
  old_groups integer[] := ARRAY[]::integer[];
  is_admin boolean := pg_has_role(session_user,'chief','USAGE');
  group_id integer;
  faculty integer;
  lecture_faculty integer;
  teacher_id integer;
  pairs integer;
  minutes numeric;
  chairs integer;
  students bigint;
  saved_id integer;
  saved_revision bigint;
BEGIN
  IF NOT (is_admin OR pg_has_role(session_user,'inspector','USAGE')) THEN
    RAISE EXCEPTION USING ERRCODE='42501',MESSAGE='Schedule editor permission is required';
  END IF;
  IF current_setting('transaction_isolation') <> 'read committed' THEN
    RAISE EXCEPTION USING ERRCODE='25000',MESSAGE='Save schedule at READ COMMITTED isolation';
  END IF;
  IF p_day IS NULL OR NOT isfinite(p_day) OR p_start IS NULL OR p_end IS NULL
      OR p_kind IS NULL OR p_room IS NULL OR p_discipline IS NULL OR p_end<=p_start
      OR p_start<time '08:30' OR extract(isodow FROM p_day)=7 THEN
    RAISE EXCEPTION USING ERRCODE='22023',MESSAGE='Invalid date or time interval';
  END IF;
  IF coalesce(cardinality(p_groups),0)=0 OR array_ndims(p_groups)<>1
      OR cardinality(p_groups)<>(SELECT count(DISTINCT x) FROM unnest(p_groups) x)
      OR coalesce(cardinality(p_teachers),0)=0 OR array_ndims(p_teachers)<>1
      OR cardinality(p_teachers)<>(SELECT count(DISTINCT x) FROM unnest(p_teachers) x)
      OR (p_id IS NULL)<>(p_expected_revision IS NULL) THEN
    RAISE EXCEPTION USING ERRCODE='22023',MESSAGE='Unique groups, unique teachers and a valid revision are required';
  END IF;

  -- Every writer goes through this row. Subsequent VOLATILE statements see the previous commit.
  UPDATE app.schedule_write_gate SET generation=generation+1 WHERE singleton;
  IF NOT FOUND THEN
    RAISE EXCEPTION USING ERRCODE='55000', MESSAGE='Schedule write gate is missing';
  END IF;

  IF EXISTS (SELECT 1 FROM app.schedule_closed_days c WHERE c.day=p_day) THEN
    RAISE EXCEPTION USING ERRCODE='23514',MESSAGE='The schedule date is closed';
  END IF;
  IF p_id IS NOT NULL THEN
    SELECT * INTO previous FROM public."Занятие" z WHERE z.id=p_id;
    IF NOT FOUND THEN
      RAISE EXCEPTION USING ERRCODE='P0002',MESSAGE='Lesson was not found';
    END IF;
    SELECT coalesce(array_agg(g."Код группы"),ARRAY[]::integer[]) INTO old_groups
    FROM public."Участие групп в занятиях" g WHERE g."Код занятия"=p_id;
  END IF;

  FOR group_id IN SELECT DISTINCT n FROM unnest(old_groups||p_groups) AS n LOOP
    faculty := app.group_faculty(group_id);
    IF NOT is_admin AND (faculty IS NULL OR NOT EXISTS (
      SELECT 1 FROM app.schedule_inspector_faculties f WHERE f.login_role=session_user AND f.faculty_id=faculty
    )) THEN
      RAISE EXCEPTION USING ERRCODE='42501',MESSAGE='Group belongs to a faculty outside the inspector scope';
    END IF;
  END LOOP;
  IF p_id IS NOT NULL AND previous."Версия"<>p_expected_revision THEN
    RAISE EXCEPTION USING ERRCODE='40001',MESSAGE='Lesson was changed; reload before saving';
  END IF;

  IF EXISTS (SELECT 1 FROM unnest(p_groups) x WHERE NOT EXISTS (SELECT 1 FROM public."Учебная группа" g WHERE g.id=x))
      OR EXISTS (SELECT 1 FROM unnest(p_teachers) x WHERE NOT EXISTS (SELECT 1 FROM public."Преподаватель" p WHERE p.id=x))
      OR NOT EXISTS (SELECT 1 FROM public."Дисциплина" d WHERE d.id=p_discipline) THEN
    RAISE EXCEPTION USING ERRCODE='23503',MESSAGE='Unknown group, teacher or discipline';
  END IF;
  SELECT a."Количество посадочных мест" INTO chairs FROM public."Аудитория" a WHERE a.id=p_room;
  IF NOT FOUND THEN
    RAISE EXCEPTION USING ERRCODE='23503',MESSAGE='Unknown room';
  END IF;
  SELECT sum(g."Количество студентов") INTO students FROM public."Учебная группа" g WHERE g.id=ANY(p_groups);
  IF students>chairs THEN
    RAISE EXCEPTION USING ERRCODE='23514',MESSAGE='Room capacity is insufficient for the assigned groups';
  END IF;

  minutes := extract(epoch FROM (p_end-p_start))/60;
  IF p_id IS NULL OR (previous."Время начала",previous."Время окончания",previous."Вид занятия")
                      IS DISTINCT FROM (p_start,p_end,p_kind) THEN
    IF (p_kind IN ('лекция','семинар') AND minutes<>95)
        OR (p_kind='лабораторная работа' AND minutes<190) THEN
      RAISE EXCEPTION USING ERRCODE='23514',MESSAGE='Duration does not match the published pair rule';
    END IF;
  END IF;
  pairs := app.pair_cost(p_kind,p_start,p_end);

  FOREACH group_id IN ARRAY p_groups LOOP
    IF p_kind='лекция' AND cardinality(p_groups)>1 THEN
      faculty := app.group_faculty(group_id);
      IF faculty IS NULL OR (lecture_faculty IS NOT NULL AND lecture_faculty<>faculty) THEN
        RAISE EXCEPTION USING ERRCODE='23514',MESSAGE='A lecture stream requires groups from one faculty';
      END IF;
      lecture_faculty := faculty;
    END IF;

    -- Unchanged historical assignments are preserved; a move rechecks the term.
    IF p_id IS NULL OR NOT group_id=ANY(old_groups)
      OR previous."Дата" IS DISTINCT FROM p_day
      OR (previous."Код дисциплины",previous."Вид занятия") IS DISTINCT FROM (p_discipline,p_kind) THEN
      IF NOT EXISTS (
        SELECT 1 FROM public."Учебная группа" g
        JOIN public."Обучение групп" a ON a."Код группы"=g.id
        JOIN public."Учебный план" p ON p.id=a."Код плана" AND p."Год набора"=g."Год набора"
        JOIN app.schedule_terms t ON t.cohort=p."Год набора" AND t.semester=p."Семестр"
        WHERE g.id=group_id AND p."Код дисциплины"=p_discipline AND p."Вид занятия"=p_kind
          AND p_day>=t.starts_on AND p_day<t.ends_before
          AND (SELECT count(*) FROM app.schedule_terms c
            WHERE c.cohort=t.cohort AND p_day>=c.starts_on AND p_day<c.ends_before)=1
      ) THEN
        RAISE EXCEPTION USING ERRCODE='23514',MESSAGE='No matching curriculum entry in a uniquely configured term';
      END IF;
    END IF;
  END LOOP;

  IF EXISTS (
    SELECT 1 FROM public."Занятие" z
    WHERE z.id IS DISTINCT FROM p_id AND z."Дата"=p_day AND z."Время начала"<p_end AND p_start<z."Время окончания"
      AND (z."Код аудитории"=p_room OR EXISTS (
        SELECT 1 FROM public."Участие групп в занятиях" g WHERE g."Код занятия"=z.id AND g."Код группы"=ANY(p_groups)
      ) OR EXISTS (
        SELECT 1 FROM public."Проведение занятий" t WHERE t."Код занятия"=z.id AND t."Код преподавателя"=ANY(p_teachers)
      ))
  ) THEN
    RAISE EXCEPTION USING ERRCODE='23P01',MESSAGE='Schedule overlap for a room, group or teacher';
  END IF;

  FOREACH group_id IN ARRAY p_groups LOOP
    IF pairs+coalesce((
      SELECT sum(app.pair_cost(z."Вид занятия",z."Время начала",z."Время окончания"))
      FROM public."Занятие" z JOIN public."Участие групп в занятиях" g ON g."Код занятия"=z.id
      WHERE z.id IS DISTINCT FROM p_id AND z."Дата"=p_day AND g."Код группы"=group_id),0)>6 THEN
      RAISE EXCEPTION USING ERRCODE='23514',MESSAGE='Group daily workload exceeds six pairs';
    END IF;
  END LOOP;
  FOREACH teacher_id IN ARRAY p_teachers LOOP
    IF pairs+coalesce((
      SELECT sum(app.pair_cost(z."Вид занятия",z."Время начала",z."Время окончания"))
      FROM public."Занятие" z JOIN public."Проведение занятий" t ON t."Код занятия"=z.id
      WHERE z.id IS DISTINCT FROM p_id AND z."Дата"=p_day AND t."Код преподавателя"=teacher_id),0)>6 THEN
      RAISE EXCEPTION USING ERRCODE='23514',MESSAGE='Teacher daily workload exceeds six pairs';
    END IF;
  END LOOP;

  IF p_id IS NULL THEN
    INSERT INTO public."Занятие" ("Дата","Время начала","Время окончания","Вид занятия","Код аудитории","Код дисциплины")
    VALUES (p_day,p_start,p_end,p_kind,p_room,p_discipline) RETURNING id,"Версия" INTO saved_id,saved_revision;
  ELSE
    UPDATE public."Занятие" z SET "Дата"=p_day,"Время начала"=p_start,"Время окончания"=p_end,
      "Вид занятия"=p_kind,"Код аудитории"=p_room,"Код дисциплины"=p_discipline,"Версия"=z."Версия"+1
    WHERE z.id=p_id RETURNING z.id,z."Версия" INTO saved_id,saved_revision;
    DELETE FROM public."Участие групп в занятиях" g WHERE g."Код занятия"=saved_id AND NOT g."Код группы"=ANY(p_groups);
    DELETE FROM public."Проведение занятий" t WHERE t."Код занятия"=saved_id AND NOT t."Код преподавателя"=ANY(p_teachers);
  END IF;
  INSERT INTO public."Участие групп в занятиях" ("Код занятия","Код группы")
    SELECT saved_id,x FROM unnest(p_groups) x WHERE NOT EXISTS (
      SELECT 1 FROM public."Участие групп в занятиях" g WHERE g."Код занятия"=saved_id AND g."Код группы"=x);
  INSERT INTO public."Проведение занятий" ("Код занятия","Код преподавателя")
    SELECT saved_id,x FROM unnest(p_teachers) x WHERE NOT EXISTS (
      SELECT 1 FROM public."Проведение занятий" t WHERE t."Код занятия"=saved_id AND t."Код преподавателя"=x);
  RETURN QUERY SELECT saved_id,saved_revision;
END $$;

REVOKE ALL ON ALL FUNCTIONS IN SCHEMA app,app_api FROM PUBLIC;
GRANT EXECUTE ON FUNCTION app_api.list_faculties() TO reader;
GRANT EXECUTE ON FUNCTION app_api.save_lesson(integer,bigint,date,time,time,public."вид_занятия",integer,integer,integer[],integer[])
  TO chief,inspector;
RESET ROLE;

CREATE TRIGGER trg_schedule_api_only BEFORE INSERT OR UPDATE OR DELETE OR TRUNCATE ON public."Занятие"
FOR EACH STATEMENT EXECUTE FUNCTION app.require_schedule_api();
CREATE TRIGGER trg_schedule_api_only BEFORE INSERT OR UPDATE OR DELETE OR TRUNCATE ON public."Участие групп в занятиях"
FOR EACH STATEMENT EXECUTE FUNCTION app.require_schedule_api();
CREATE TRIGGER trg_schedule_api_only BEFORE INSERT OR UPDATE OR DELETE OR TRUNCATE ON public."Проведение занятий"
FOR EACH STATEMENT EXECUTE FUNCTION app.require_schedule_api();

INSERT INTO app.schema_migrations(version) VALUES (2);
