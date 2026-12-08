\encoding UTF8
SAVEPOINT study_schedule_regression;
\ir schedule-fixtures.sql
ALTER SEQUENCE public."Учебный план_id_seq" RESTART WITH 973000;
ALTER SEQUENCE public."Обучение групп_id_seq" RESTART WITH 973000;
ALTER SEQUENCE public."Занятие_id_seq" RESTART WITH 973000;
ALTER SEQUENCE public."Участие групп в занятиях_id_seq" RESTART WITH 973000;
ALTER SEQUENCE public."Проведение занятий_id_seq" RESTART WITH 973000;

INSERT INTO public."Учебная группа" (id,"Шифр группы","Год набора","Количество студентов")
VALUES (-973001,'TERM-G1',2098,10);

DO $$
DECLARE
  suffix text := encode(app.gen_random_bytes(8),'hex');
  pass text := encode(app.gen_random_bytes(24),'hex');
  a text; i text; t text; m text;
  specialty text := (SELECT "Код специальности"::text FROM public."Учебный план" WHERE id=-8911);
  lesson_id integer; shared_id integer; new_id integer; original jsonb; plan_record integer; association integer;
  plan_data jsonb := jsonb_build_object('Код специальности',specialty,'Код дисциплины','-8901','Вид занятия','лекция',
      'Год набора','2099','Курс','1','Семестр','2','Количество часов','20');
BEGIN
  PERFORM app.provision_user('workspace_a'||suffix,'Workspace editor fixture',pass,'administrator',NULL,NULL,false);
  PERFORM app.provision_user('workspace_i'||suffix,'Workspace inspector fixture',pass,'inspector',app.group_faculty(-8901),NULL,false);
  PERFORM app.provision_user('workspace_m'||suffix,'Workspace methodist fixture',pass,'methodist',app.group_faculty(-8903),NULL,false);
  PERFORM app.provision_user('workspace_t'||suffix,'Workspace teacher fixture',pass,'teacher',NULL,-8901,false);

  SET SESSION AUTHORIZATION schedule_bureau_client;
  SELECT token INTO STRICT a FROM app_api.sign_in('workspace_a'||suffix,pass);
  SELECT token INTO STRICT i FROM app_api.sign_in('workspace_i'||suffix,pass);
  SELECT token INTO STRICT m FROM app_api.sign_in('workspace_m'||suffix,pass);
  SELECT token INTO STRICT t FROM app_api.sign_in('workspace_t'||suffix,pass);
  IF (SELECT count(*) FROM app_api.get_menu(a) WHERE is_implemented AND code IN
      ('reference.study-plans','reference.group-plans','schedule.lessons','schedule.groups','schedule.teachers'))<>5 THEN
    RAISE EXCEPTION 'The curriculum and schedule menus are not enabled';
  END IF;
  IF NOT EXISTS (SELECT FROM app_api.list_reference(i,'reference.study-plans') WHERE id=-8911 AND labels->>'Код специальности' IS NOT NULL)
     OR EXISTS (SELECT FROM app_api.list_reference(i,'reference.study-plans') WHERE id=-8921)
     OR EXISTS (SELECT FROM app_api.list_reference(m,'reference.group-plans') WHERE row_values->>'Код группы'='-8901')
     OR NOT EXISTS (SELECT FROM app_api.reference_options(a,'reference.group-plans') WHERE field='Код плана' AND value='-8911')
     OR NOT EXISTS (SELECT FROM app_api.reference_options(a,'reference.study-plans') WHERE field='Вид занятия' AND value='лекция') THEN
    RAISE EXCEPTION 'Curriculum scope or lookup labels are incorrect';
  END IF;

  SELECT s.lesson_id INTO lesson_id FROM app_api.save_lesson(i,NULL,NULL,'2099-09-07','08:30','10:05','лекция',
    -8901,-8901,ARRAY[-8901],ARRAY[-8901]) s;
  SELECT s.lesson_id INTO shared_id FROM app_api.save_lesson(a,NULL,NULL,'2099-09-07','12:00','13:35','семинар',
    -8902,-8901,ARRAY[-8901,-8903],ARRAY[-8901,-8902]) s;
  IF NOT EXISTS (SELECT FROM app_api.list_lessons(i,'2099-09-07','2099-09-07')
       WHERE id=lesson_id AND revision=0 AND editable AND group_ids=ARRAY[-8901] AND teacher_names<>'')
     OR NOT EXISTS (SELECT FROM app_api.list_lessons(i,NULL,NULL)
       WHERE id=shared_id AND NOT editable AND group_ids=ARRAY[-8901])
     OR NOT EXISTS (SELECT FROM app_api.list_lessons(m,NULL,NULL)
       WHERE id=shared_id AND NOT editable AND group_ids=ARRAY[-8903])
     OR EXISTS (SELECT FROM app_api.list_lessons(m,NULL,NULL) WHERE id=lesson_id)
     OR NOT EXISTS (SELECT FROM app_api.list_lessons(t,NULL,NULL)
       WHERE id=shared_id AND NOT editable AND teacher_ids=ARRAY[-8901] AND cardinality(group_ids)=2)
     OR EXISTS (SELECT FROM app_api.list_lessons(a,'2099-09-08','2099-09-08') WHERE id IN (lesson_id,shared_id))
     OR EXISTS (SELECT FROM app_api.lesson_options(i) WHERE field='group' AND value='-8903') THEN
    RAISE EXCEPTION 'Lesson view scope, dates or editor options are incorrect';
  END IF;
  BEGIN
    PERFORM app_api.lesson_options(t);
    RAISE EXCEPTION 'A teacher could open instructor editing options';
  EXCEPTION WHEN insufficient_privilege THEN NULL; END;
  BEGIN
    PERFORM app_api.delete_lesson(i,lesson_id,0);
    RAISE EXCEPTION 'An inspector deleted a lesson';
  EXCEPTION WHEN insufficient_privilege THEN NULL; END;

  plan_record := app_api.change_reference(a,'reference.study-plans','W',NULL,NULL,plan_data);
  BEGIN
    PERFORM app_api.change_reference(a,'reference.group-plans','W',NULL,NULL,
      jsonb_build_object('Код группы','-973001','Код плана',plan_record::text));
    RAISE EXCEPTION 'An incompatible enrollment year was accepted';
  EXCEPTION WHEN check_violation THEN NULL; END;
  association := app_api.change_reference(a,'reference.group-plans','W',NULL,NULL,
    jsonb_build_object('Код группы','-8902','Код плана',plan_record::text));
  PERFORM app_api.change_reference(a,'reference.study-plans','E',plan_record,plan_data,plan_data||'{"Количество часов":"22"}'::jsonb);
  SELECT row_values INTO STRICT original FROM app_api.list_reference(a,'reference.study-plans') WHERE id=plan_record;
  IF original->>'Количество часов'<>'22' OR
     NOT EXISTS (SELECT FROM app_api.list_reference(i,'reference.group-plans') WHERE id=association AND labels->>'Код плана' IS NOT NULL) THEN
    RAISE EXCEPTION 'The plan edit or group link was lost';
  END IF;
  BEGIN
    PERFORM app_api.change_reference(a,'reference.study-plans','E',plan_record,original,original||'{"Семестр":"3"}'::jsonb);
    RAISE EXCEPTION 'A linked plan was moved to a different semester';
  EXCEPTION WHEN check_violation THEN NULL; END;

  BEGIN
    PERFORM app_api.save_schedule_term(a,2099,2,'2099-09-29','2099-11-01',NULL,NULL);
    RAISE EXCEPTION 'Overlapping terms were accepted';
  EXCEPTION WHEN exclusion_violation THEN NULL; END;
  PERFORM app_api.save_schedule_term(a,2099,2,'2099-10-01','2099-11-01',NULL,NULL);
  IF NOT EXISTS (SELECT FROM app_api.list_schedule_terms(a) WHERE cohort=2099 AND semester=2 AND ends_before='2099-11-01') THEN
    RAISE EXCEPTION 'The added term could not be read';
  END IF;
  SELECT s.lesson_id INTO new_id FROM app_api.save_lesson(i,NULL,NULL,'2099-10-05','08:30','10:05','лекция',
    -8901,-8901,ARRAY[-8902],ARRAY[-8902]) s;
  BEGIN
    PERFORM app_api.save_lesson(i,NULL,NULL,'2099-10-05','08:45','10:20','лекция',
      -8901,-8901,ARRAY[-8902],ARRAY[-8902]);
    RAISE EXCEPTION 'An overlapping lesson was accepted';
  EXCEPTION WHEN exclusion_violation THEN NULL; END;
  BEGIN
    PERFORM app_api.save_schedule_term(a,2099,2,'2099-10-06','2099-11-01','2099-10-01','2099-11-01');
    RAISE EXCEPTION 'A term edit excluded an existing lesson';
  EXCEPTION WHEN check_violation THEN NULL; END;
  SELECT row_values INTO STRICT original FROM app_api.list_reference(a,'reference.group-plans') WHERE id=association;
  BEGIN
    PERFORM app_api.change_reference(a,'reference.group-plans','D',association,original,NULL);
    RAISE EXCEPTION 'A plan assignment used by a lesson was deleted';
  EXCEPTION WHEN check_violation THEN NULL; END;
  PERFORM app_api.save_lesson(i,new_id,0,'2099-10-05','10:05','11:40','лекция',
    -8901,-8901,ARRAY[-8902],ARRAY[-8901]);
  IF NOT EXISTS (SELECT FROM app_api.list_lessons(i,'2099-10-05','2099-10-05')
      WHERE id=new_id AND revision=1 AND starts_at='10:05' AND teacher_ids=ARRAY[-8901]) THEN
    RAISE EXCEPTION 'Edited lesson time or teacher did not persist';
  END IF;
  BEGIN
    PERFORM app_api.delete_lesson(a,new_id,0);
    RAISE EXCEPTION 'A stale lesson was deleted';
  EXCEPTION WHEN serialization_failure THEN NULL; END;
  PERFORM app_api.delete_lesson(a,new_id,1);
  IF EXISTS (SELECT FROM app_api.list_lessons(a,NULL,NULL) WHERE id=new_id) THEN
    RAISE EXCEPTION 'The deleted lesson is still visible';
  END IF;
  PERFORM app_api.change_reference(a,'reference.group-plans','D',association,original,NULL);
  SELECT row_values INTO STRICT original FROM app_api.list_reference(a,'reference.study-plans') WHERE id=plan_record;
  PERFORM app_api.change_reference(a,'reference.study-plans','D',plan_record,original,NULL);
  RESET SESSION AUTHORIZATION;
  IF EXISTS (SELECT FROM public."Участие групп в занятиях" WHERE "Код занятия"=new_id)
     OR EXISTS (SELECT FROM public."Проведение занятий" WHERE "Код занятия"=new_id) THEN
    RAISE EXCEPTION 'The lesson deletion left dangling assignments';
  END IF;
END $$;

ROLLBACK TO SAVEPOINT study_schedule_regression;
RELEASE SAVEPOINT study_schedule_regression;
