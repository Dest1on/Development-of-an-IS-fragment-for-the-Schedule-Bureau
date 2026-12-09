\encoding UTF8
SAVEPOINT schedule_regression;
DO $$
BEGIN
  IF current_database() <> 'schedule_bureau_course_dev' THEN
    RAISE EXCEPTION 'Tests require schedule_bureau_course_dev';
  END IF;
END $$;

CREATE FUNCTION pg_temp.assert_ok(result boolean, label text) RETURNS void LANGUAGE plpgsql AS $$
BEGIN
  IF result IS DISTINCT FROM true THEN RAISE EXCEPTION 'FAILED: %',label; END IF;
  RAISE NOTICE 'OK: %',label;
END $$;

CREATE FUNCTION pg_temp.expect_error(command text, code text, label text, message_fragment text DEFAULT NULL)
RETURNS void LANGUAGE plpgsql AS $$
DECLARE actual_code text; actual_message text;
BEGIN
  BEGIN
    EXECUTE command;
  EXCEPTION WHEN OTHERS THEN
    GET STACKED DIAGNOSTICS actual_code=RETURNED_SQLSTATE, actual_message=MESSAGE_TEXT;
  END;
  PERFORM pg_temp.assert_ok(actual_code=code AND (message_fragment IS NULL OR position(message_fragment IN actual_message)>0),
    format('%s (expected %s, got %s: %s)',label,code,actual_code,actual_message));
END $$;

-- Explicit high sequence values are confined to this savepoint.
ALTER SEQUENCE public."Занятие_id_seq" RESTART WITH 901000;
ALTER SEQUENCE public."Участие групп в занятиях_id_seq" RESTART WITH 901000;
ALTER SEQUENCE public."Проведение занятий_id_seq" RESTART WITH 901000;

\ir schedule-fixtures.sql
DO $$
BEGIN
  IF EXISTS (SELECT FROM app.schedule_inspector_faculties WHERE login_role = 'inspector_user') THEN
    DELETE FROM app.schedule_inspector_faculties WHERE login_role = 'inspector_user';
  END IF;
END $$;
INSERT INTO app.schedule_inspector_faculties VALUES ('inspector_user',app.group_faculty(-8901));

CREATE FUNCTION pg_temp.save_slot(day date, starts time, room integer, g integer, t integer,
  kind public."вид_занятия" DEFAULT 'лекция', duration interval DEFAULT interval '95 minutes')
RETURNS integer LANGUAGE sql AS $$
SELECT s.lesson_id FROM app_api.save_lesson(NULL,NULL,day,starts,starts+duration,kind,room,-8901,ARRAY[g],
  CASE WHEN kind='лабораторная работа' THEN ARRAY[t,-8903] ELSE ARRAY[t] END) s
$$;

SELECT pg_temp.save_slot('2099-09-07','08:30',-8901,-8901,-8901) AS base_id \gset
SELECT pg_temp.assert_ok(
  (SELECT count(*)=1 FROM public."Участие групп в занятиях" WHERE "Код занятия"=:base_id)
  AND (SELECT count(*)=1 FROM public."Проведение занятий" WHERE "Код занятия"=:base_id),'atomic create');
SELECT pg_temp.expect_error($q$SELECT pg_temp.save_slot('2099-09-07','08:45',-8901,-8902,-8902)$q$,'23P01','room overlap');
SELECT pg_temp.expect_error($q$SELECT pg_temp.save_slot('2099-09-07','08:45',-8902,-8901,-8902)$q$,'23P01','group overlap');
SELECT pg_temp.expect_error($q$SELECT pg_temp.save_slot('2099-09-07','08:45',-8902,-8902,-8901)$q$,'23P01','teacher overlap');
SELECT pg_temp.save_slot('2099-09-07','10:05',-8901,-8901,-8901) AS adjacent_id \gset

SELECT pg_temp.expect_error(format($q$SELECT * FROM app_api.save_lesson(%s,0,'2099-09-07','09:00','10:35','лекция',-8901,-8901,ARRAY[-8901],ARRAY[-8901])$q$,
  :adjacent_id),'23P01','cannot move into existing slot');
SELECT pg_temp.assert_ok((SELECT "Время начала"=time '10:05' AND "Версия"=0 FROM public."Занятие" WHERE id=:adjacent_id),'failed move keeps old time and revision');
SELECT pg_temp.expect_error(format($q$SELECT * FROM app_api.save_lesson(%s,0,'2099-09-08','08:30','10:05','лекция',-8902,-8902,ARRAY[-8901],ARRAY[-8903])$q$,
  :adjacent_id),'23514','invalid curriculum rolls back edit','curriculum');
SELECT pg_temp.assert_ok((SELECT "Код дисциплины"=-8901 AND "Версия"=0 FROM public."Занятие" WHERE id=:adjacent_id)
  AND EXISTS (SELECT FROM public."Проведение занятий" WHERE "Код занятия"=:adjacent_id AND "Код преподавателя"=-8901),'failed edit keeps commitments');
SELECT pg_temp.expect_error($q$SELECT * FROM app_api.save_lesson(NULL,NULL,'2099-09-07','12:00','13:35','лекция',-8904,-8901,ARRAY[-8901],ARRAY[-8901])$q$,'23514','room capacity','capacity');
SELECT pg_temp.expect_error($q$SELECT pg_temp.save_slot('2099-09-06','08:30',-8901,-8901,-8901)$q$,'22023','Sunday unavailable');
SELECT pg_temp.expect_error($q$SELECT pg_temp.save_slot('2099-09-09','08:30',-8901,-8901,-8901)$q$,'23514','configured day closed','closed');
SELECT pg_temp.expect_error($q$SELECT pg_temp.save_slot('2099-09-10','08:00',-8901,-8901,-8901)$q$,'22023','schedule starts at 08:30');
SELECT pg_temp.expect_error($q$SELECT pg_temp.save_slot('2099-09-10','08:30',-8901,-8901,-8901,'лекция',interval '90 minutes')$q$,'23514','one pair duration','Duration');
SELECT pg_temp.expect_error($q$SELECT pg_temp.save_slot('2099-10-01','08:30',-8901,-8901,-8901)$q$,'23514','configured term end exclusive','curriculum');
SELECT pg_temp.expect_error(format($q$SELECT * FROM app_api.save_lesson(%s,0,'2099-10-01','10:05','11:40','лекция',-8901,-8901,ARRAY[-8901],ARRAY[-8901])$q$,
  :adjacent_id),'23514','move outside the term cannot bypass curriculum','curriculum');

SELECT lesson_id AS stream_id FROM app_api.save_lesson(NULL,NULL,'2099-09-08','08:30','10:05','лекция',-8901,-8901,ARRAY[-8901,-8902],ARRAY[-8901,-8902]) \gset
SELECT pg_temp.assert_ok((SELECT count(*)=2 FROM public."Участие групп в занятиях" WHERE "Код занятия"=:stream_id)
  AND (SELECT count(*)=2 FROM public."Проведение занятий" WHERE "Код занятия"=:stream_id),'two groups and teachers');
SELECT pg_temp.expect_error($q$SELECT * FROM app_api.save_lesson(NULL,NULL,'2099-09-08','12:00','13:35','лекция',-8901,-8901,ARRAY[-8901,-8903],ARRAY[-8901])$q$,'23514','cross-faculty lecture stream','one faculty');
SELECT pg_temp.expect_error($q$SELECT pg_temp.save_slot('2099-09-08','09:00',-8903,-8903,-8902)$q$,'23P01','second teacher conflicts');
SELECT revision AS new_revision FROM app_api.save_lesson(:stream_id,0,'2099-09-08','10:05','11:40','лекция',-8902,-8901,
  ARRAY[-8901],ARRAY[-8903]) \gset
SELECT pg_temp.assert_ok(:new_revision=1
  AND (SELECT count(*)=1 FROM public."Проведение занятий" WHERE "Код занятия"=:stream_id)
  AND (SELECT count(*)=1 FROM public."Участие групп в занятиях" WHERE "Код занятия"=:stream_id),'atomic replacement and new revision');
SELECT pg_temp.expect_error(format($q$SELECT * FROM app_api.save_lesson(%s,0,'2099-09-08','10:05','11:40','лекция',-8902,-8901,ARRAY[-8901],ARRAY[-8903])$q$,
  :stream_id),'40001','stale edit refuses overwrite');

-- Six one-pair assignments are allowed, including the old trigger's fifth assignment.
SELECT pg_temp.save_slot('2099-09-10',(time '08:30'+n*interval '95 minutes'),-8901,-8901,-8901) FROM generate_series(0,5) n;
SELECT pg_temp.assert_ok((SELECT count(*)=6 FROM public."Занятие" WHERE "Дата"='2099-09-10'), 'fifth and sixth pair accepted');
SELECT pg_temp.expect_error($q$SELECT pg_temp.save_slot('2099-09-10','18:00',-8902,-8901,-8902)$q$,'23514','seventh group pair','Group');
SELECT pg_temp.expect_error($q$SELECT pg_temp.save_slot('2099-09-10','18:00',-8902,-8902,-8901)$q$,'23514','seventh teacher pair','Teacher');
SELECT pg_temp.expect_error(format($q$SELECT * FROM app_api.save_lesson(%s,0,'2099-09-10','18:00','19:35','лекция',-8902,-8901,ARRAY[-8901],ARRAY[-8903])$q$,
  :base_id),'23514','date-only bypass is closed for a full day','Group');
SELECT pg_temp.save_slot('2099-09-11',(time '08:30'+n*interval '190 minutes'),-8901,-8901,-8901,'лабораторная работа','190 minutes') FROM generate_series(0,2) n;
SELECT pg_temp.expect_error($q$SELECT pg_temp.save_slot('2099-09-11','18:00',-8902,-8901,-8902)$q$,'23514','three labs consume six pairs','Group');

DO $$
DECLARE outcome text; ok boolean; outside_id integer;
BEGIN
  SELECT z.lesson_id INTO outside_id FROM app_api.save_lesson(NULL,NULL,'2099-09-12','12:00','13:35','лекция',-8901,-8901,
       ARRAY[-8903],ARRAY[-8903]) z;
  SET SESSION AUTHORIZATION inspector_user;
  BEGIN
    PERFORM app_api.save_lesson(NULL,NULL,'2099-09-12','08:30','10:05','лекция',-8901,-8901,ARRAY[-8901],ARRAY[-8901]);
    ok := true;
  EXCEPTION WHEN OTHERS THEN
    RAISE EXCEPTION 'Scoped inspector could not save: %',SQLERRM;
  END;
  BEGIN
    PERFORM app_api.save_lesson(NULL,NULL,'2099-09-12','10:05','11:40','лекция',-8901,-8901,ARRAY[-8903],ARRAY[-8901]);
  EXCEPTION WHEN OTHERS THEN outcome := SQLSTATE;
  END;
  RESET SESSION AUTHORIZATION;
  PERFORM pg_temp.assert_ok(ok AND outcome='42501','inspector creates in scope and cannot create outside scope');

  outcome := NULL;
  SET SESSION AUTHORIZATION inspector_user;
  BEGIN
    PERFORM app_api.save_lesson(outside_id,0,'2099-09-12','13:45','15:20','лекция',-8901,-8901,ARRAY[-8901],ARRAY[-8903]);
  EXCEPTION WHEN OTHERS THEN outcome := SQLSTATE;
  END;
  RESET SESSION AUTHORIZATION;
  PERFORM pg_temp.assert_ok(outcome='42501','inspector cannot take an existing out-of-scope lesson');

  outcome := NULL;
  SET SESSION AUTHORIZATION inspector_user;
  BEGIN
    UPDATE public."Занятие" SET "Дата"='2099-09-14' WHERE id=outside_id;
  EXCEPTION WHEN OTHERS THEN outcome := SQLSTATE;
  END;
  RESET SESSION AUTHORIZATION;
  PERFORM pg_temp.assert_ok(outcome='42501' AND NOT has_table_privilege('inspector_user','public."Учебная группа"','UPDATE'),
    'direct update denied without expanding rights to groups');

  outcome := NULL;
  SET SESSION AUTHORIZATION reader_user_1;
  SELECT count(*)>0 INTO ok FROM app_api.list_faculties();
  BEGIN
    PERFORM app_api.save_lesson(NULL,NULL,'2099-09-12','15:30','17:05','лекция',-8901,-8901,ARRAY[-8901],ARRAY[-8901]);
  EXCEPTION WHEN OTHERS THEN outcome := SQLSTATE;
  END;
  RESET SESSION AUTHORIZATION;
  PERFORM pg_temp.assert_ok(ok AND outcome='42501','diagnostic reader can list faculties and cannot save lessons');
END $$;

SELECT pg_temp.expect_error('UPDATE public."Занятие" SET "Дата"="Дата" WHERE false','42501','direct mutation guarded');
SELECT pg_temp.assert_ok((SELECT count(*)=6 FROM public."Занятие" WHERE id IN (85,86,88,89,96,99)
    AND CASE WHEN (SELECT max(version) FROM app.schema_migrations)>=17 THEN
      "Время окончания"-"Время начала"=CASE WHEN "Вид занятия"='лабораторная работа'
        THEN interval '190 minutes' ELSE interval '95 minutes' END
    ELSE "Версия"=0 END), 'six historical lessons are retained with the duration for this schema version');

ROLLBACK TO SAVEPOINT schedule_regression;
RELEASE SAVEPOINT schedule_regression;
SELECT 'SCHEDULE_SINGLE_SESSION_TESTS_PASSED';
