\set ON_ERROR_STOP on
\encoding UTF8
BEGIN;
SET LOCAL search_path TO pg_catalog, public;
SET LOCAL statement_timeout TO '60s';
SET LOCAL lock_timeout TO '5s';
SET LOCAL track_functions TO 'pl';
DO $$
BEGIN
  IF current_database() <> 'schedule_bureau_course_dev' THEN
    RAISE EXCEPTION 'Diagnostics is restricted to schedule_bureau_course_dev';
  END IF;
END $$;

SELECT jsonb_build_object('kind','plan_mismatch','lesson_id',z.id,'date',z."Дата",'start',z."Время начала",
 'end',z."Время окончания",'group_id',g.id,'group_code',g."Шифр группы",'assignment_id',ug.id,
 'discipline_id',d.id,'discipline',d."Название",'lesson_type',z."Вид занятия",
 'planned_for_discipline',coalesce((SELECT jsonb_agg(jsonb_build_object('plan_id',p.id,
      'type',p."Вид занятия",'term',p."Семестр",'hours',p."Количество часов") ORDER BY p.id)
    FROM public."Обучение групп" og JOIN public."Учебный план" p ON p.id=og."Код плана"
    WHERE og."Код группы"=g.id AND p."Код дисциплины"=d.id),'[]'::jsonb),
 'teachers',(SELECT jsonb_agg(p."Код преподавателя" ORDER BY p."Код преподавателя")
    FROM public."Проведение занятий" p WHERE p."Код занятия"=z.id))
FROM public."Участие групп в занятиях" ug JOIN public."Занятие" z ON z.id=ug."Код занятия"
JOIN public."Учебная группа" g ON g.id=ug."Код группы"
JOIN public."Дисциплина" d ON d.id=z."Код дисциплины"
WHERE NOT EXISTS (
  SELECT 1 FROM public."Обучение групп" og JOIN public."Учебный план" p ON p.id=og."Код плана"
  WHERE og."Код группы"=g.id AND p."Код дисциплины"=d.id AND p."Вид занятия"=z."Вид занятия")
ORDER BY z.id,g.id;

SELECT jsonb_build_object('kind','auth','role',r,
 'read_lesson',has_table_privilege(r,'public."Занятие"','SELECT'),
 'create_lesson',has_table_privilege(r,'public."Занятие"','INSERT'),
 'edit_lesson',has_table_privilege(r,'public."Занятие"','UPDATE'),
 'delete_lesson',has_table_privilege(r,'public."Занятие"','DELETE'),
 'insert_assignment',has_table_privilege(r,'public."Участие групп в занятиях"','INSERT'),
 'read_group',has_table_privilege(r,'public."Учебная группа"','SELECT'),
 'update_group',has_table_privilege(r,'public."Учебная группа"','UPDATE'),
 'execute_duration',has_function_privilege(r,'public.calculate_lesson_duration(time,time)','EXECUTE'))
FROM unnest(ARRAY['chief_user','inspector_user','methodist_user','teacher_user','reader_user_1']) r;

CREATE TEMPORARY TABLE diagnostic_result (
  id text PRIMARY KEY, observed text NOT NULL, sqlstate text, detail jsonb
) ON COMMIT DROP;

DO $$
DECLARE
  lesson public."Занятие"%ROWTYPE;
  teacher public."Преподаватель"%ROWTYPE;
  base_date date; daily_date date; monday date;
  group_a integer; group_b integer; teacher_a integer; teacher_b integer;
  room_b integer; room_c integer; sample_group_code text;
  status text; message text; total integer; n integer; before_calls bigint;
BEGIN
  IF EXISTS (SELECT FROM public."Занятие" WHERE id<=0 OR id>=900000)
    OR EXISTS (SELECT FROM public."Участие групп в занятиях" WHERE id<=0 OR id>=900000)
    OR EXISTS (SELECT FROM public."Проведение занятий" WHERE id<=0 OR id>=900000)
    OR EXISTS (SELECT FROM public."Преподаватель" WHERE id<=0) THEN
    RAISE EXCEPTION 'Diagnostic IDs are already in use';
  END IF;

  SELECT * INTO STRICT lesson FROM public."Занятие" ORDER BY id LIMIT 1;
  SELECT * INTO STRICT teacher FROM public."Преподаватель" ORDER BY id LIMIT 1;
  SELECT min("Дата")+100 INTO STRICT base_date FROM public."Занятие";
  SELECT min(id),max(id) INTO group_a,group_b FROM public."Учебная группа";
  SELECT min(id),max(id) INTO teacher_a,teacher_b FROM public."Преподаватель";
  SELECT min(id),max(id) INTO room_b,room_c FROM public."Аудитория" WHERE id<>lesson."Код аудитории";
  SELECT g."Шифр группы" INTO STRICT sample_group_code FROM public."Учебная группа" g
  WHERE EXISTS (SELECT FROM public."Обучение групп" p WHERE p."Код группы"=g.id)
  ORDER BY g.id LIMIT 1;
  daily_date := base_date+7;
  SELECT date_trunc('week',(max("Дата")+35)::timestamp)::date INTO STRICT monday FROM public."Занятие";

  INSERT INTO public."Занятие" VALUES (-101,base_date,'08:30','10:00',lesson."Вид занятия",lesson."Код аудитории",lesson."Код дисциплины");
  INSERT INTO public."Проведение занятий" VALUES (-101,-101,teacher_a);
  INSERT INTO public."Участие групп в занятиях" VALUES (-101,-101,group_a);
  INSERT INTO diagnostic_result VALUES ('S01','accepted','00000',jsonb_build_object('lesson',-101));
  BEGIN
    INSERT INTO public."Занятие" VALUES (-102,base_date,'10:00','09:00',lesson."Вид занятия",lesson."Код аудитории",lesson."Код дисциплины");
    INSERT INTO diagnostic_result VALUES ('S02','accepted','00000',NULL);
  EXCEPTION WHEN OTHERS THEN
    INSERT INTO diagnostic_result VALUES ('S02','rejected',SQLSTATE,jsonb_build_object('error',SQLERRM));
  END;
  BEGIN
    INSERT INTO public."Занятие" VALUES (-103,base_date,'08:30','10:00',lesson."Вид занятия",-99999,lesson."Код дисциплины");
    INSERT INTO diagnostic_result VALUES ('S03','accepted','00000',NULL);
  EXCEPTION WHEN OTHERS THEN
    INSERT INTO diagnostic_result VALUES ('S03','rejected',SQLSTATE,jsonb_build_object('error',SQLERRM));
  END;

  BEGIN
    INSERT INTO public."Занятие" VALUES (-110,base_date,'09:00','09:45',lesson."Вид занятия",lesson."Код аудитории",lesson."Код дисциплины");
    INSERT INTO diagnostic_result VALUES ('S04','accepted','00000',NULL);
  EXCEPTION WHEN OTHERS THEN
    INSERT INTO diagnostic_result VALUES ('S04','rejected',SQLSTATE,jsonb_build_object('error',SQLERRM));
  END;
  BEGIN
    INSERT INTO public."Занятие" VALUES (-111,base_date,'09:00','09:45',lesson."Вид занятия",room_b,lesson."Код дисциплины");
    INSERT INTO public."Проведение занятий" VALUES (-111,-111,teacher_a);
    INSERT INTO diagnostic_result VALUES ('S05','accepted','00000',NULL);
  EXCEPTION WHEN OTHERS THEN
    INSERT INTO diagnostic_result VALUES ('S05','rejected',SQLSTATE,jsonb_build_object('error',SQLERRM));
  END;
  BEGIN
    INSERT INTO public."Занятие" VALUES (-112,base_date,'09:00','09:45',lesson."Вид занятия",room_c,lesson."Код дисциплины");
    INSERT INTO public."Участие групп в занятиях" VALUES (-112,-112,group_a);
    INSERT INTO diagnostic_result VALUES ('S06','accepted','00000',NULL);
  EXCEPTION WHEN OTHERS THEN
    INSERT INTO diagnostic_result VALUES ('S06','rejected',SQLSTATE,jsonb_build_object('error',SQLERRM));
  END;
  INSERT INTO public."Занятие" VALUES (-113,base_date,'10:00','11:30',lesson."Вид занятия",lesson."Код аудитории",lesson."Код дисциплины");
  INSERT INTO public."Проведение занятий" VALUES (-113,-113,teacher_a);
  INSERT INTO public."Участие групп в занятиях" VALUES (-113,-113,group_a);
  INSERT INTO diagnostic_result VALUES ('S07','accepted','00000',NULL);

  INSERT INTO public."Участие групп в занятиях" VALUES (-114,-101,group_b);
  INSERT INTO public."Проведение занятий" VALUES (-114,-101,teacher_b);
  INSERT INTO diagnostic_result VALUES ('S08','accepted','00000',jsonb_build_object(
    'groups',(SELECT count(*) FROM public."Участие групп в занятиях" WHERE "Код занятия"=-101),
    'teachers',(SELECT count(*) FROM public."Проведение занятий" WHERE "Код занятия"=-101)));
  BEGIN
    INSERT INTO public."Проведение занятий" VALUES (-115,-101,teacher_b);
    INSERT INTO diagnostic_result VALUES ('S09','accepted','00000',NULL);
  EXCEPTION WHEN OTHERS THEN
    INSERT INTO diagnostic_result VALUES ('S09','rejected',SQLSTATE,jsonb_build_object('error',SQLERRM));
  END;

  FOR n IN 1..5 LOOP
    INSERT INTO public."Занятие" VALUES (-200-n,daily_date,time '08:30'+(n-1)*interval '100 minutes',
      time '10:00'+(n-1)*interval '100 minutes',lesson."Вид занятия",room_b,lesson."Код дисциплины");
    INSERT INTO public."Проведение занятий" VALUES (-200-n,-200-n,teacher_b);
    IF n<5 THEN
      INSERT INTO public."Участие групп в занятиях" VALUES (-200-n,-200-n,group_a);
    END IF;
  END LOOP;
  INSERT INTO diagnostic_result VALUES ('S10','accepted','00000',jsonb_build_object('group_assignments',4,'teacher_assignments',5));
  BEGIN
    INSERT INTO public."Участие групп в занятиях" VALUES (-205,-205,group_a);
    INSERT INTO diagnostic_result VALUES ('S11','accepted','00000',NULL);
  EXCEPTION WHEN OTHERS THEN
    INSERT INTO diagnostic_result VALUES ('S11','rejected',SQLSTATE,jsonb_build_object('error',SQLERRM));
  END;
  INSERT INTO public."Занятие" VALUES (-206,daily_date+1,'17:00','18:30',lesson."Вид занятия",room_b,lesson."Код дисциплины");
  INSERT INTO public."Участие групп в занятиях" VALUES (-206,-206,group_a);
  UPDATE public."Занятие" SET "Дата"=daily_date WHERE id=-206;
  SELECT count(*) INTO total FROM public."Участие групп в занятиях" u JOIN public."Занятие" z ON z.id=u."Код занятия"
  WHERE u."Код группы"=group_a AND z."Дата"=daily_date;
  INSERT INTO diagnostic_result VALUES ('S12','accepted','00000',jsonb_build_object('assignments_after_move',total));

  INSERT INTO public."Занятие" VALUES (-210,daily_date+4,'08:30','10:00',lesson."Вид занятия",room_b,lesson."Код дисциплины");
  SET LOCAL ROLE inspector_user;
  status := '00000';
  message := current_user;
  BEGIN
    INSERT INTO public."Участие групп в занятиях" VALUES (-210,-210,group_a);
  EXCEPTION WHEN OTHERS THEN
    GET STACKED DIAGNOSTICS status=RETURNED_SQLSTATE, message=MESSAGE_TEXT;
  END;
  RESET ROLE;
  INSERT INTO diagnostic_result VALUES ('S13',CASE WHEN status='00000' THEN 'accepted' ELSE 'rejected' END,status,jsonb_build_object('error_or_role',message));
  IF status<>'00000' THEN
    INSERT INTO public."Участие групп в занятиях" VALUES (-210,-210,group_a);
    INSERT INTO diagnostic_result VALUES ('S14','accepted','00000',NULL);
  END IF;

  SET LOCAL ROLE inspector_user;
  total := public.calculate_lesson_duration(time '08:30',time '10:00');
  RESET ROLE;
  INSERT INTO diagnostic_result VALUES ('S15','accepted','00000',jsonb_build_object('duration_minutes',total));
  BEGIN
    PERFORM public.calculate_lesson_duration(time '10:00',time '08:30');
    INSERT INTO diagnostic_result VALUES ('S16','accepted','00000',NULL);
  EXCEPTION WHEN OTHERS THEN
    INSERT INTO diagnostic_result VALUES ('S16','rejected',SQLSTATE,jsonb_build_object('error',SQLERRM));
  END;
  SET LOCAL ROLE teacher_user;
  status := '00000';
  BEGIN
    PERFORM public.calculate_lesson_duration(time '08:30',time '10:00');
  EXCEPTION WHEN OTHERS THEN
    GET STACKED DIAGNOSTICS status=RETURNED_SQLSTATE;
  END;
  RESET ROLE;
  INSERT INTO diagnostic_result VALUES ('S17',CASE WHEN status='00000' THEN 'accepted' ELSE 'rejected' END,status,NULL);
  INSERT INTO diagnostic_result VALUES ('S18','observed','00000',jsonb_build_object(
    'null_input_returns_null',public.calculate_lesson_duration(NULL,time '10:00') IS NULL,
    'long_lesson_minutes',public.calculate_lesson_duration(time '08:30',time '11:50')));

  INSERT INTO public."Преподаватель" (id,"Фамилия","Имя","Код кафедры","Код должности")
  VALUES (-301,'AuditBefore','Audit',teacher."Код кафедры",teacher."Код должности");
  SELECT coalesce((SELECT calls FROM pg_stat_xact_user_functions WHERE funcid='public.student_surname_change()'::regprocedure),0)
    INTO before_calls;
  UPDATE public."Преподаватель" SET "Фамилия"='AuditAfter' WHERE id=-301;
  INSERT INTO diagnostic_result VALUES ('S19','updated','00000',jsonb_build_object(
    'trigger_calls',coalesce((SELECT calls FROM pg_stat_xact_user_functions
      WHERE funcid='public.student_surname_change()'::regprocedure),0)-before_calls,
    'new_surname',(SELECT "Фамилия" FROM public."Преподаватель" WHERE id=-301)));
  BEGIN
    CALL public.make_week_schedule(sample_group_code,monday+1);
    INSERT INTO diagnostic_result VALUES ('S20','accepted','00000',NULL);
  EXCEPTION WHEN OTHERS THEN
    INSERT INTO diagnostic_result VALUES ('S20','rejected',SQLSTATE,jsonb_build_object('error',SQLERRM));
  END;

  -- Transactional sequence restarts isolate nextval calls made inside the procedure.
  ALTER SEQUENCE public."Занятие_id_seq" RESTART WITH 900000;
  ALTER SEQUENCE public."Проведение занятий_id_seq" RESTART WITH 900000;
  ALTER SEQUENCE public."Участие групп в занятиях_id_seq" RESTART WITH 900000;
  CALL public.make_week_schedule(sample_group_code,monday);
  INSERT INTO diagnostic_result VALUES ('S21','accepted','00000',jsonb_build_object(
    'monday',monday,'lessons',(SELECT count(*) FROM public."Занятие" WHERE id>=900000),
    'teachers',(SELECT count(*) FROM public."Проведение занятий" WHERE id>=900000),
    'groups',(SELECT count(*) FROM public."Участие групп в занятиях" WHERE id>=900000)));
END $$;

SELECT jsonb_build_object('kind','test','id',id,'observed',observed,'sqlstate',sqlstate,'detail',detail)
FROM diagnostic_result ORDER BY id;
SELECT jsonb_build_object('kind','complete','database',current_database(),'tests',(SELECT count(*) FROM diagnostic_result));
ROLLBACK;
