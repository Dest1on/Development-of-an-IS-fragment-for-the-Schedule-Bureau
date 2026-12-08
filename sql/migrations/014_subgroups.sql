\encoding UTF8
SET LOCAL search_path=pg_catalog;
DO $$
BEGIN
  IF current_database()<>'schedule_bureau_course_dev'
     OR (SELECT max(version) FROM app.schema_migrations) IS DISTINCT FROM 13 THEN
    RAISE EXCEPTION 'Subgroups require migration 013 on the development database';
  END IF;
END $$;

ALTER TABLE public."Участие групп в занятиях" ADD COLUMN "Подгруппа" smallint NOT NULL DEFAULT 0
  CHECK ("Подгруппа" BETWEEN 0 AND 2);

SET LOCAL ROLE pg_database_owner;

CREATE FUNCTION app.participants(p_students integer,p_part integer) RETURNS integer
LANGUAGE sql IMMUTABLE STRICT SET search_path=pg_catalog,pg_temp AS $$
  SELECT CASE p_part WHEN 1 THEN (p_students+1)/2 WHEN 2 THEN p_students/2 ELSE p_students END
$$;

CREATE FUNCTION app.group_assignment_caption(p_code text,p_part integer) RETURNS text
LANGUAGE sql IMMUTABLE STRICT SET search_path=pg_catalog,pg_temp AS $$
  SELECT CASE WHEN p_part=0 THEN p_code ELSE p_code||' ('||p_part||'-я подгруппа)' END
$$;


CREATE FUNCTION app.save_lesson_parts_core(
  p_id integer, p_expected_revision bigint, p_day date, p_start time, p_end time,
  p_kind public."вид_занятия", p_room integer, p_discipline integer,
  p_groups integer[], p_teachers integer[], p_parts integer[]
) RETURNS TABLE(lesson_id integer, revision bigint)
LANGUAGE plpgsql SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
  previous public."Занятие"%ROWTYPE;
  old_groups integer[] := ARRAY[]::integer[];
  current_group integer;
  parts integer[];
  slot record;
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

  IF p_parts IS NULL THEN
    SELECT array_agg(coalesce(a."Подгруппа"::integer,0) ORDER BY u.position) INTO parts
    FROM unnest(p_groups) WITH ORDINALITY AS u(group_id,position)
    LEFT JOIN public."Участие групп в занятиях" a ON a."Код занятия"=p_id AND a."Код группы"=u.group_id;
  ELSE
    parts := ARRAY(SELECT part FROM unnest(p_parts) AS part);
  END IF;
  IF cardinality(parts) IS DISTINCT FROM cardinality(p_groups) OR (p_parts IS NOT NULL AND array_ndims(p_parts)<>1)
     OR EXISTS (SELECT FROM unnest(parts) p WHERE p IS NULL OR p NOT BETWEEN 0 AND 2) THEN
    RAISE EXCEPTION USING ERRCODE='22023',MESSAGE='Every group must have a valid assignment part';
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
  IF p_kind<>'лабораторная работа' AND EXISTS (SELECT FROM unnest(parts) p WHERE p<>0) THEN
    RAISE EXCEPTION USING ERRCODE='23514',CONSTRAINT='subgroup_laboratory_only',MESSAGE='Subgroups are assigned to laboratory lessons';
  END IF;
  IF EXISTS (
    SELECT FROM unnest(p_groups,parts) AS n(group_id,part) JOIN public."Учебная группа" g ON g.id=n.group_id
    WHERE n.part<>0 AND g."Количество студентов"<2
  ) THEN
    RAISE EXCEPTION USING ERRCODE='23514',CONSTRAINT='subgroup_minimum_size',MESSAGE='At least two students are required to split a group';
  END IF;
  IF p_kind='лабораторная работа' AND (
      p_id IS NULL OR (previous."Дата",previous."Время начала",previous."Время окончания",previous."Вид занятия",
                      previous."Код аудитории",previous."Код дисциплины") IS DISTINCT FROM
                     (p_day,p_start,p_end,p_kind,p_room,p_discipline)
      OR EXISTS (
        (SELECT u.group_id,u.part FROM unnest(p_groups,parts) AS u(group_id,part)
         EXCEPT SELECT g."Код группы",g."Подгруппа"::integer FROM public."Участие групп в занятиях" g WHERE g."Код занятия"=p_id)
        UNION ALL
        (SELECT g."Код группы",g."Подгруппа"::integer FROM public."Участие групп в занятиях" g WHERE g."Код занятия"=p_id
         EXCEPT SELECT u.group_id,u.part FROM unnest(p_groups,parts) AS u(group_id,part))
      )
      OR ARRAY(SELECT x FROM unnest(p_teachers) x ORDER BY x) IS DISTINCT FROM
         ARRAY(SELECT t."Код преподавателя" FROM public."Проведение занятий" t WHERE t."Код занятия"=p_id
               ORDER BY t."Код преподавателя")
    ) AND (cardinality(p_groups)<>1 OR cardinality(p_teachers)<>CASE WHEN parts[1]=0 THEN 2 ELSE 1 END) THEN
    RAISE EXCEPTION USING ERRCODE='23514',CONSTRAINT='laboratory_assignments',
      MESSAGE='A laboratory requires one subgroup and one teacher or one whole group and two teachers';
  END IF;
  SELECT sum(app.participants(g."Количество студентов",n.part)) INTO students
  FROM unnest(p_groups,parts) AS n(group_id,part) JOIN public."Учебная группа" g ON g.id=n.group_id;
  IF students>chairs THEN
    RAISE EXCEPTION USING ERRCODE='23514',MESSAGE='Room capacity is insufficient for the assigned groups';
  END IF;

  minutes := extract(epoch FROM (p_end-p_start))/60;
  IF p_id IS NULL OR (previous."Время начала",previous."Время окончания",previous."Вид занятия")
                      IS DISTINCT FROM (p_start,p_end,p_kind) THEN
    IF (p_kind IN ('лекция','семинар') AND minutes<>95)
        OR (p_kind='лабораторная работа' AND minutes<>190) THEN
      RAISE EXCEPTION USING ERRCODE='23514',MESSAGE='Duration does not match the published pair rule';
    END IF;
  END IF;
  pairs := app.pair_cost(p_kind,p_start,p_end);

  FOREACH current_group IN ARRAY p_groups LOOP
    IF p_kind='лекция' AND cardinality(p_groups)>1 THEN
      faculty := app.group_faculty(current_group);
      IF faculty IS NULL OR (lecture_faculty IS NOT NULL AND lecture_faculty<>faculty) THEN
        RAISE EXCEPTION USING ERRCODE='23514',MESSAGE='A lecture stream requires groups from one faculty';
      END IF;
      lecture_faculty := faculty;
    END IF;

    -- Unchanged historical assignments are preserved; a move rechecks the term.
    IF p_id IS NULL OR NOT current_group=ANY(old_groups)
      OR EXISTS (
        SELECT FROM public."Участие групп в занятиях" g
        JOIN unnest(p_groups,parts) AS n(group_id,part) ON n.group_id=g."Код группы"
        WHERE g."Код занятия"=p_id AND g."Код группы"=current_group AND g."Подгруппа"<>n.part
      )
      OR previous."Дата" IS DISTINCT FROM p_day
      OR (previous."Код дисциплины",previous."Вид занятия") IS DISTINCT FROM (p_discipline,p_kind) THEN
      IF NOT EXISTS (
        SELECT 1 FROM public."Учебная группа" g
        JOIN public."Обучение групп" a ON a."Код группы"=g.id
        JOIN public."Учебный план" p ON p.id=a."Код плана" AND p."Год набора"=g."Год набора"
        JOIN app.schedule_terms t ON t.cohort=p."Год набора" AND t.semester=p."Семестр"
        WHERE g.id=current_group AND p."Код дисциплины"=p_discipline AND p."Вид занятия"=p_kind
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
        SELECT FROM public."Участие групп в занятиях" g
        JOIN unnest(p_groups,parts) AS n(group_id,part) ON n.group_id=g."Код группы"
        WHERE g."Код занятия"=z.id AND (g."Подгруппа"=0 OR n.part=0 OR g."Подгруппа"=n.part)
      ) OR EXISTS (
        SELECT 1 FROM public."Проведение занятий" t WHERE t."Код занятия"=z.id AND t."Код преподавателя"=ANY(p_teachers)
      ))
  ) THEN
    RAISE EXCEPTION USING ERRCODE='23P01',MESSAGE='Schedule overlap for a room, group or teacher';
  END IF;

  FOR slot IN SELECT n.group_id,half.number
    FROM unnest(p_groups,parts) n(group_id,part) CROSS JOIN (VALUES (1),(2)) half(number)
    WHERE n.part=0 OR n.part=half.number
  LOOP
    IF pairs+coalesce((
      SELECT sum(app.pair_cost(z."Вид занятия",z."Время начала",z."Время окончания"))
      FROM public."Занятие" z JOIN public."Участие групп в занятиях" g ON g."Код занятия"=z.id
      WHERE z.id IS DISTINCT FROM p_id AND z."Дата"=p_day AND g."Код группы"=slot.group_id
        AND (g."Подгруппа"=0 OR g."Подгруппа"=slot.number)),0)>6 THEN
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
    DELETE FROM public."Участие групп в занятиях" g WHERE g."Код занятия"=saved_id AND NOT EXISTS (
      SELECT FROM unnest(p_groups,parts) AS n(group_id,part) WHERE g."Код группы"=n.group_id AND g."Подгруппа"=n.part
    );
    DELETE FROM public."Проведение занятий" t WHERE t."Код занятия"=saved_id AND NOT t."Код преподавателя"=ANY(p_teachers);
  END IF;
  INSERT INTO public."Участие групп в занятиях" ("Код занятия","Код группы","Подгруппа")
    SELECT saved_id,n.group_id,n.part FROM unnest(p_groups,parts) AS n(group_id,part) WHERE NOT EXISTS (
      SELECT 1 FROM public."Участие групп в занятиях" g WHERE g."Код занятия"=saved_id AND g."Код группы"=n.group_id);
  INSERT INTO public."Проведение занятий" ("Код занятия","Код преподавателя")
    SELECT saved_id,x FROM unnest(p_teachers) x WHERE NOT EXISTS (
      SELECT 1 FROM public."Проведение занятий" t WHERE t."Код занятия"=saved_id AND t."Код преподавателя"=x);
  RETURN QUERY SELECT saved_id,saved_revision;
END $$;

CREATE FUNCTION app_api.save_lesson_parts(
  p_token text,p_id integer,p_expected_revision bigint,p_day date,p_start time,p_end time,
  p_kind public."вид_занятия",p_room integer,p_discipline integer,p_groups integer[],p_teachers integer[],p_parts integer[]
) RETURNS TABLE(lesson_id integer,revision bigint)
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
DECLARE actor bigint; account app.users%ROWTYPE; group_id integer;
  old_groups integer[]; old_teachers integer[];
BEGIN
  PERFORM app.require_permission(p_token,'schedule.lessons',CASE WHEN p_id IS NULL THEN 'W' ELSE 'E' END);
  PERFORM app.lock_schedule_write();
  actor := app.require_permission(p_token,'schedule.lessons',CASE WHEN p_id IS NULL THEN 'W' ELSE 'E' END);
  SELECT u.* INTO STRICT account FROM app.users u WHERE u.user_id=actor;
  SELECT coalesce(array_agg(g."Код группы"),ARRAY[]::integer[]) INTO old_groups
    FROM public."Участие групп в занятиях" g WHERE g."Код занятия"=p_id;
  SELECT coalesce(array_agg(t."Код преподавателя"),ARRAY[]::integer[]) INTO old_teachers
    FROM public."Проведение занятий" t WHERE t."Код занятия"=p_id;
  IF account.role_id<>1 THEN
    FOR group_id IN SELECT DISTINCT n FROM unnest(old_groups||coalesce(p_groups,ARRAY[]::integer[])) n LOOP
      IF app.group_faculty(group_id) IS DISTINCT FROM account.faculty_id THEN
        RAISE EXCEPTION USING ERRCODE='42501',MESSAGE='Group belongs to a faculty outside the inspector scope';
      END IF;
    END LOOP;
  END IF;
  IF EXISTS (SELECT unnest(p_groups) EXCEPT SELECT unnest(old_groups)) THEN
    PERFORM app.require_permission(p_token,'schedule.groups','W');
  END IF;
  IF EXISTS (SELECT unnest(old_groups) EXCEPT SELECT unnest(p_groups)) THEN
    PERFORM app.require_permission(p_token,'schedule.groups','D');
  END IF;
  IF EXISTS (
    SELECT FROM public."Участие групп в занятиях" g
    JOIN unnest(p_groups,p_parts) AS n(group_id,part) ON g."Код группы"=n.group_id
    WHERE g."Код занятия"=p_id AND g."Подгруппа"<>n.part
  ) THEN
    PERFORM app.require_permission(p_token,'schedule.groups','E');
  END IF;
  IF EXISTS (SELECT unnest(p_teachers) EXCEPT SELECT unnest(old_teachers)) THEN
    PERFORM app.require_permission(p_token,'schedule.teachers','W');
  END IF;
  IF EXISTS (SELECT unnest(old_teachers) EXCEPT SELECT unnest(p_teachers)) THEN
    PERFORM app.require_permission(p_token,'schedule.teachers','D');
  END IF;
  RETURN QUERY SELECT * FROM app.save_lesson_parts_core(p_id,p_expected_revision,p_day,p_start,p_end,p_kind,p_room,
    p_discipline,p_groups,p_teachers,p_parts);
END $$;


CREATE OR REPLACE FUNCTION app.save_lesson_core(
  p_id integer,p_expected_revision bigint,p_day date,p_start time,p_end time,
  p_kind public."вид_занятия",p_room integer,p_discipline integer,p_groups integer[],p_teachers integer[])
RETURNS TABLE(lesson_id integer,revision bigint)
LANGUAGE sql SET search_path=pg_catalog,pg_temp AS $$
  SELECT * FROM app.save_lesson_parts_core(p_id,p_expected_revision,p_day,p_start,p_end,p_kind,p_room,p_discipline,
    p_groups,p_teachers,NULL)
$$;

CREATE OR REPLACE FUNCTION app_api.save_lesson(
  p_token text,p_id integer,p_expected_revision bigint,p_day date,p_start time,p_end time,
  p_kind public."вид_занятия",p_room integer,p_discipline integer,p_groups integer[],p_teachers integer[])
RETURNS TABLE(lesson_id integer,revision bigint)
LANGUAGE sql SECURITY DEFINER SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0 AS $$
  SELECT * FROM app_api.save_lesson_parts(p_token,p_id,p_expected_revision,p_day,p_start,p_end,p_kind,p_room,p_discipline,
    p_groups,p_teachers,NULL)
$$;

CREATE FUNCTION app_api.list_schedule_details(p_token text,p_from date,p_to date)
RETURNS TABLE(id integer,revision bigint,day date,starts_at time,ends_at time,kind text,
    room_id integer,room text,discipline_id integer,discipline text,
    group_ids integer[],group_names text,teacher_ids integer[],teacher_names text,editable boolean,group_parts integer[])
LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0 AS $$
  SELECT l.id,l.revision,l.day,l.starts_at,l.ends_at,l.kind,l.room_id,l.room,l.discipline_id,l.discipline,
         l.group_ids,coalesce(visible.names,''),l.teacher_ids,l.teacher_names,l.editable,coalesce(visible.parts,ARRAY[]::integer[])
  FROM app_api.list_lessons(p_token,p_from,p_to) l
  CROSS JOIN LATERAL (
    SELECT string_agg(app.group_assignment_caption(g."Шифр группы",a."Подгруппа"),', ' ORDER BY u.position) AS names,
           array_agg(a."Подгруппа"::integer ORDER BY u.position) AS parts
    FROM unnest(l.group_ids) WITH ORDINALITY AS u(group_id,position)
    JOIN public."Участие групп в занятиях" a ON a."Код занятия"=l.id AND a."Код группы"=u.group_id
    JOIN public."Учебная группа" g ON g.id=u.group_id
  ) visible ORDER BY l.day,l.starts_at,l.id
$$;

CREATE FUNCTION app_api.list_assignment_details(p_token text,p_code text,p_from date,p_to date)
RETURNS TABLE(id integer,revision bigint,day date,starts_at time,ends_at time,kind text,
    room_id integer,room text,discipline_id integer,discipline text,
    group_ids integer[],group_names text,teacher_ids integer[],teacher_names text,editable boolean,
    group_parts integer[],assignee_id integer,assignee_name text)
LANGUAGE plpgsql STABLE SECURITY DEFINER
SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0 AS $$
BEGIN
  IF p_code IS NULL OR p_code NOT IN ('schedule.groups','schedule.teachers') THEN
    RAISE EXCEPTION USING ERRCODE='22023',MESSAGE='Unknown assignment type';
  END IF;
  PERFORM app.require_permission(p_token,p_code,'R');
  RETURN QUERY SELECT l.*,a.id,a.name
  FROM app_api.list_schedule_details(p_token,p_from,p_to) l
  CROSS JOIN LATERAL (
    SELECT g.id,app.group_assignment_caption(g."Шифр группы",u.part) AS name
    FROM unnest(l.group_ids,l.group_parts) AS u(group_id,part) JOIN public."Учебная группа" g ON g.id=u.group_id
    WHERE p_code='schedule.groups'
    UNION ALL
    SELECT t.id,concat_ws(' ',t."Фамилия",t."Имя",nullif(t."Отчество",''))
    FROM public."Преподаватель" t WHERE p_code='schedule.teachers' AND t.id=ANY(l.teacher_ids)
  ) a ORDER BY a.name,l.day,l.starts_at,l.id,a.id;
END $$;

CREATE FUNCTION app_api.lesson_part_options(p_token text)
RETURNS TABLE(field text,value text,label text)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0 AS $$
  WITH options AS MATERIALIZED (SELECT * FROM app_api.lesson_options(p_token))
  SELECT o.field,o.value,o.label FROM options o
  UNION ALL
  SELECT 'group'||h.part::text,o.value,
         concat(app.group_assignment_caption(g."Шифр группы",h.part),' · ',
                app.participants(g."Количество студентов",h.part),' чел.')
  FROM options o JOIN public."Учебная группа" g ON g.id::text=o.value
  CROSS JOIN (VALUES (1),(2)) h(part)
  WHERE o.field='group' AND g."Количество студентов">=2
  ORDER BY 1,3,2
$$;


CREATE OR REPLACE FUNCTION app.check_resource_fields(p_code text,p_id integer,p_old jsonb,p_new jsonb)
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
    IF new_size<2 AND EXISTS (
      SELECT FROM public."Участие групп в занятиях" WHERE "Код группы"=p_id AND "Подгруппа">0
    ) THEN
      RAISE EXCEPTION USING ERRCODE='23514',CONSTRAINT='reference_lesson_capacity',
        MESSAGE='The group contains scheduled subgroups';
    END IF;
    IF new_size>(p_old->>'Количество студентов')::integer AND EXISTS (
      SELECT FROM public."Участие групп в занятиях" affected
      JOIN public."Занятие" l ON l.id=affected."Код занятия"
      JOIN public."Аудитория" r ON r.id=l."Код аудитории"
      JOIN public."Участие групп в занятиях" m ON m."Код занятия"=l.id
      JOIN public."Учебная группа" g ON g.id=m."Код группы"
      WHERE affected."Код группы"=p_id
      GROUP BY l.id,r."Количество посадочных мест"
      HAVING sum(app.participants(CASE WHEN g.id=p_id THEN new_size ELSE g."Количество студентов" END,m."Подгруппа"))>r."Количество посадочных мест"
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
      WHERE l."Код аудитории"=p_id GROUP BY l.id HAVING sum(app.participants(g."Количество студентов",m."Подгруппа"))>new_size
    ) THEN
      RAISE EXCEPTION USING ERRCODE='23514',CONSTRAINT='reference_lesson_capacity',
        MESSAGE='The room would not fit a scheduled group';
    END IF;
  END IF;
END $$;

CREATE OR REPLACE FUNCTION app_api.document_schedule(p_token text,p_code text,p_target integer,p_from date,p_to date)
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
    SELECT count(*) AS amount,string_agg(app.group_assignment_caption(g."Шифр группы",a."Подгруппа"),', ' ORDER BY g."Шифр группы",g.id) AS names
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

CREATE OR REPLACE FUNCTION app_api.document_sql_rows(p_token text)
RETURNS TABLE(дата date,начало time,конец time,дисциплина text,вид text,аудитория text,группы text,преподаватели text)
LANGUAGE plpgsql STABLE SECURITY DEFINER
SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
BEGIN
  PERFORM app.require_permission(p_token,'documents.sql','R');
  RETURN QUERY SELECT l.day,l.starts_at,l.ends_at,l.discipline,l.kind,l.room,l.group_names,l.teacher_names
  FROM app_api.list_schedule_details(p_token,NULL,NULL) l;
END $$;


REVOKE ALL ON FUNCTION app.participants(integer,integer),app.group_assignment_caption(text,integer),
  app.save_lesson_parts_core(integer,bigint,date,time,time,public."вид_занятия",integer,integer,integer[],integer[],integer[]),
  app_api.save_lesson_parts(text,integer,bigint,date,time,time,public."вид_занятия",integer,integer,integer[],integer[],integer[]),
  app_api.list_schedule_details(text,date,date),app_api.list_assignment_details(text,text,date,date),
  app_api.lesson_part_options(text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION
  app_api.save_lesson_parts(text,integer,bigint,date,time,time,public."вид_занятия",integer,integer,integer[],integer[],integer[]),
  app_api.list_schedule_details(text,date,date),app_api.list_assignment_details(text,text,date,date),
  app_api.lesson_part_options(text) TO schedule_bureau_client;
RESET ROLE;
INSERT INTO app.schema_migrations(version) VALUES (14);
