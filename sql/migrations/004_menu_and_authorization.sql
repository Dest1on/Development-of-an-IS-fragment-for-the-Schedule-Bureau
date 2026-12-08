\encoding UTF8
SET LOCAL search_path=pg_catalog;
DO $$
BEGIN
  IF current_database() <> 'schedule_bureau_course_dev'
     OR (SELECT array_agg(version ORDER BY version) FROM app.schema_migrations) IS DISTINCT FROM ARRAY[1,2,3] THEN
    RAISE EXCEPTION 'Application menu requires the development database at migration 003';
  END IF;
END $$;
SET LOCAL ROLE pg_database_owner;
INSERT INTO app.menu_items(code,caption,sort_order,target_kind) VALUES
  ('schedule','Расписание',10,'group'),
  ('reference','Справочники',20,'group'),
  ('documents','Документы',30,'group'),
  ('analytics','Аналитика',40,'group'),
  ('account','Разное',50,'group'),
  ('help','Справка',60,'group');

INSERT INTO app.menu_items(code,parent_id,caption,sort_order,target_kind,module_dll,entry_point,is_active,is_implemented)
SELECT v.code,p.menu_id,v.caption,v.position,v.kind,v.dll,v.entry_point,v.active,v.implemented
FROM (VALUES
  ('schedule.lessons','schedule','Занятия',10,'module','ScheduleBureau.Schedule.dll','LessonsPage',true,false),
  ('schedule.groups','schedule','Назначения групп',20,'module','ScheduleBureau.Schedule.dll','LessonGroupsPage',true,false),
  ('schedule.teachers','schedule','Назначения преподавателей',30,'module','ScheduleBureau.Schedule.dll','LessonTeachersPage',true,false),
  ('reference.faculties','reference','Факультеты',10,'module','ScheduleBureau.Reference.dll','FacultiesPage',true,true),
  ('reference.departments','reference','Кафедры',20,'module','ScheduleBureau.Reference.dll','DepartmentsPage',true,false),
  ('reference.specialties','reference','Специальности',30,'module','ScheduleBureau.Reference.dll','SpecialtiesPage',true,false),
  ('reference.groups','reference','Учебные группы',40,'module','ScheduleBureau.Reference.dll','GroupsPage',true,false),
  ('reference.teachers','reference','Преподаватели',50,'module','ScheduleBureau.Reference.dll','TeachersPage',true,false),
  ('reference.positions','reference','Должности',60,'module','ScheduleBureau.Reference.dll','PositionsPage',true,false),
  ('reference.degrees','reference','Учёные степени',70,'module','ScheduleBureau.Reference.dll','DegreesPage',true,false),
  ('reference.disciplines','reference','Дисциплины',80,'module','ScheduleBureau.Reference.dll','DisciplinesPage',true,false),
  ('reference.control-forms','reference','Формы контроля',90,'module','ScheduleBureau.Reference.dll','ControlFormsPage',true,false),
  ('reference.rooms','reference','Аудитории',100,'module','ScheduleBureau.Reference.dll','RoomsPage',true,false),
  ('reference.study-plans','reference','Учебные планы',110,'module','ScheduleBureau.Reference.dll','StudyPlansPage',true,false),
  ('reference.group-plans','reference','Обучение групп',120,'module','ScheduleBureau.Reference.dll','GroupPlansPage',true,false),
  ('reference.discipline-controls','reference','Формы контроля дисциплин',130,'module','ScheduleBureau.Reference.dll','DisciplineControlsPage',true,false),
  ('reference.room-departments','reference','Закрепление аудиторий',140,'module','ScheduleBureau.Reference.dll','RoomDepartmentsPage',true,false),
  ('reference.teacher-degrees','reference','Степени преподавателей',150,'module','ScheduleBureau.Reference.dll','TeacherDegreesPage',true,false),
  ('documents.group','documents','Расписание группы',10,'module','ScheduleBureau.Documents.dll','GroupSchedulePage',true,false),
  ('documents.faculty','documents','Расписание факультета',20,'module','ScheduleBureau.Documents.dll','FacultySchedulePage',true,false),
  ('documents.teacher','documents','Расписание преподавателя',30,'module','ScheduleBureau.Documents.dll','TeacherSchedulePage',true,false),
  ('documents.rooms','documents','Занятость аудиторий',40,'module','ScheduleBureau.Documents.dll','RoomOccupancyPage',false,false),
  ('analytics.dashboard','analytics','Панель расписания',10,'module','ScheduleBureau.Analytics.dll','DashboardPage',true,false),
  ('account.settings','account','Настройка',10,'module','ScheduleBureau.Support.dll','SettingsPage',true,false),
  ('account.password','account','Сменить пароль',20,'host',NULL,'ChangePassword',true,true),
  ('account.logout','account','Выход',30,'host',NULL,'SignOut',true,true),
  ('help.guide','help','Руководство пользователя',10,'module','ScheduleBureau.Support.dll','UserGuidePage',true,false),
  ('help.about','help','О программе',20,'module','ScheduleBureau.Support.dll','AboutPage',true,false)
) v(code,parent,caption,position,kind,dll,entry_point,active,implemented)
JOIN app.menu_items p ON p.code=v.parent;

INSERT INTO app.role_menu_permissions(role_id,menu_id,can_read,can_create,can_edit,can_delete)
SELECT r.role_id,m.menu_id,strpos(x.flags,'R')>0,strpos(x.flags,'W')>0,
  strpos(x.flags,'E')>0,strpos(x.flags,'D')>0
FROM (VALUES
  ('schedule.lessons','RWED','RWE','R','R'),
  ('schedule.groups','RWED','RWED','R','R'),
  ('schedule.teachers','RWED','RWED','R','R'),
  ('reference.faculties','RWED','R','R',''),
  ('reference.departments','RWED','R','R',''),
  ('reference.specialties','RWED','R','R',''),
  ('reference.groups','RWED','R','R','R'),
  ('reference.teachers','RWED','R','R','R'),
  ('reference.positions','RWED','R','R',''),
  ('reference.degrees','RWED','R','R',''),
  ('reference.disciplines','RWED','R','R','R'),
  ('reference.control-forms','RWED','R','R',''),
  ('reference.rooms','RWED','R','R','R'),
  ('reference.study-plans','RWED','R','R',''),
  ('reference.group-plans','RWED','R','R',''),
  ('reference.discipline-controls','RWED','R','R',''),
  ('reference.room-departments','RWED','R','R',''),
  ('reference.teacher-degrees','RWED','R','R',''),
  ('documents.group','RW','RW','RW','RW'),
  ('documents.faculty','RW','RW','RW',''),
  ('documents.teacher','RW','RW','RW','RW'),
  ('documents.rooms','RW','RW','RW',''),
  ('analytics.dashboard','R','R','R','R'),
  ('account.settings','RE','RE','RE','RE'),
  ('account.password','RE','RE','RE','RE'),
  ('account.logout','R','R','R','R'),
  ('help.guide','R','R','R','R'),
  ('help.about','R','R','R','R')
) v(code,administrator,inspector,methodist,teacher)
JOIN app.menu_items m ON m.code=v.code
CROSS JOIN LATERAL (VALUES (1,v.administrator),(2,v.inspector),(3,v.methodist),(4,v.teacher)) x(role_id,flags)
JOIN app.roles r ON r.role_id=x.role_id;

CREATE FUNCTION app.lock_schedule_write() RETURNS void
LANGUAGE plpgsql SET search_path=pg_catalog,pg_temp
AS $$
BEGIN
  IF current_setting('transaction_isolation') <> 'read committed' THEN
    RAISE EXCEPTION USING ERRCODE='25000',MESSAGE='Save schedule at READ COMMITTED isolation';
  END IF;
  UPDATE app.schedule_write_gate SET generation=generation+1 WHERE singleton;
  IF NOT FOUND THEN
    RAISE EXCEPTION USING ERRCODE='55000', MESSAGE='Schedule write gate is missing';
  END IF;
END $$;

-- Shared rules from 002. Both public writers acquire the gate and check scope before entering.
CREATE FUNCTION app.save_lesson_core(
  p_id integer, p_expected_revision bigint, p_day date, p_start time, p_end time,
  p_kind public."вид_занятия", p_room integer, p_discipline integer,
  p_groups integer[], p_teachers integer[]
) RETURNS TABLE(lesson_id integer, revision bigint)
LANGUAGE plpgsql SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
  previous public."Занятие"%ROWTYPE;
  old_groups integer[] := ARRAY[]::integer[];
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

CREATE OR REPLACE FUNCTION app_api.save_lesson(
  p_id integer, p_expected_revision bigint, p_day date, p_start time, p_end time,
  p_kind public."вид_занятия", p_room integer, p_discipline integer,
  p_groups integer[], p_teachers integer[]
) RETURNS TABLE(lesson_id integer, revision bigint)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
AS $$
DECLARE group_id integer; faculty integer; administrator boolean := pg_has_role(session_user,'chief','USAGE');
BEGIN
  IF NOT (administrator OR pg_has_role(session_user,'inspector','USAGE')) THEN
    RAISE EXCEPTION USING ERRCODE='42501',MESSAGE='Schedule editor permission is required';
  END IF;
  PERFORM app.lock_schedule_write();
  IF NOT administrator THEN
    FOR group_id IN
      SELECT n FROM unnest(p_groups) n
      UNION SELECT g."Код группы" FROM public."Участие групп в занятиях" g WHERE g."Код занятия"=p_id
    LOOP
      faculty := app.group_faculty(group_id);
      IF faculty IS NULL OR NOT EXISTS (
        SELECT FROM app.schedule_inspector_faculties f WHERE f.login_role=session_user AND f.faculty_id=faculty
      ) THEN
        RAISE EXCEPTION USING ERRCODE='42501',MESSAGE='Group belongs to a faculty outside the inspector scope';
      END IF;
    END LOOP;
  END IF;
  RETURN QUERY SELECT * FROM app.save_lesson_core(p_id,p_expected_revision,p_day,p_start,p_end,p_kind,p_room,
    p_discipline,p_groups,p_teachers);
END $$;

CREATE FUNCTION app_api.save_lesson(
  p_token text,p_id integer,p_expected_revision bigint,p_day date,p_start time,p_end time,
  p_kind public."вид_занятия",p_room integer,p_discipline integer,p_groups integer[],p_teachers integer[]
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
  IF EXISTS (SELECT unnest(p_teachers) EXCEPT SELECT unnest(old_teachers)) THEN
    PERFORM app.require_permission(p_token,'schedule.teachers','W');
  END IF;
  IF EXISTS (SELECT unnest(old_teachers) EXCEPT SELECT unnest(p_teachers)) THEN
    PERFORM app.require_permission(p_token,'schedule.teachers','D');
  END IF;
  RETURN QUERY SELECT * FROM app.save_lesson_core(p_id,p_expected_revision,p_day,p_start,p_end,p_kind,p_room,
    p_discipline,p_groups,p_teachers);
END $$;

REVOKE ALL ON FUNCTION app.lock_schedule_write(),
  app.save_lesson_core(integer,bigint,date,time,time,public."вид_занятия",integer,integer,integer[],integer[]),
  app_api.save_lesson(text,integer,bigint,date,time,time,public."вид_занятия",integer,integer,integer[],integer[])
FROM PUBLIC;
GRANT EXECUTE ON FUNCTION
  app_api.save_lesson(text,integer,bigint,date,time,time,public."вид_занятия",integer,integer,integer[],integer[])
TO schedule_bureau_client;
RESET ROLE;
INSERT INTO app.schema_migrations(version) VALUES (4);
