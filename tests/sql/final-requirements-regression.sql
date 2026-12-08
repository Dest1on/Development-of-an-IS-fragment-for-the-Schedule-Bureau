\encoding UTF8
SAVEPOINT final_requirements;
\ir schedule-fixtures.sql
ALTER SEQUENCE public."Занятие_id_seq" RESTART WITH 975000;
ALTER SEQUENCE public."Участие групп в занятиях_id_seq" RESTART WITH 975000;
ALTER SEQUENCE public."Проведение занятий_id_seq" RESTART WITH 975000;
ALTER SEQUENCE public."Контроль дисциплин_id_seq" RESTART WITH 975000;
ALTER SEQUENCE public."Закрепление аудиторий_id_seq" RESTART WITH 975000;
ALTER SEQUENCE public."Степени преподавателей_id_seq" RESTART WITH 975000;

DO $$
DECLARE
  suffix text := encode(app.gen_random_bytes(8),'hex');
  pass text := encode(app.gen_random_bytes(24),'hex');
  administrator text; inspector text; first_part integer; second_part integer; link integer;
  association record; payload jsonb;
  degree text := (SELECT id::text FROM public."Учёная степень" ORDER BY id LIMIT 1);
  form text := (SELECT id::text FROM public."Форма контроля" ORDER BY id LIMIT 1);
  department text := (SELECT "Код кафедры"::text FROM public."Преподаватель" WHERE id=-8901);
BEGIN
  PERFORM app.provision_user('final_a'||suffix,'Final administrator fixture',pass,'administrator',NULL,NULL,false);
  PERFORM app.provision_user('final_i'||suffix,'Final inspector fixture',pass,'inspector',app.group_faculty(-8901),NULL,false);
  SET SESSION AUTHORIZATION schedule_bureau_client;
  SELECT token INTO STRICT administrator FROM app_api.sign_in('final_a'||suffix,pass);
  SELECT token INTO STRICT inspector FROM app_api.sign_in('final_i'||suffix,pass);
  IF (SELECT count(*) FROM app_api.get_menu(administrator) WHERE is_implemented AND code IN
      ('account.settings','help.about','help.guide','reference.discipline-controls',
       'reference.room-departments','reference.teacher-degrees'))<>6 THEN
    RAISE EXCEPTION 'The final pages are missing';
  END IF;
  FOR association IN SELECT * FROM (VALUES
    ('reference.discipline-controls',jsonb_build_object('Код дисциплины','-8901','Код формы контроля',form)),
    ('reference.room-departments',jsonb_build_object('Код аудитории','-8904','Код кафедры',department)),
    ('reference.teacher-degrees',jsonb_build_object('Код преподавателя','-8902','Код степени',degree))
  ) examples(code,fields) LOOP
    IF (SELECT count(DISTINCT field) FROM app_api.reference_options(administrator,association.code))<>2 THEN
      RAISE EXCEPTION 'Lookup values were not supplied for %',association.code;
    END IF;
    link := app_api.change_reference(administrator,association.code,'W',NULL,NULL,association.fields);
    SELECT row_values INTO STRICT payload FROM app_api.list_reference(administrator,association.code) WHERE id=link;
    PERFORM app_api.change_reference(administrator,association.code,'E',link,payload,payload);
    IF payload IS DISTINCT FROM association.fields THEN RAISE EXCEPTION 'Incorrect link fields'; END IF;
    PERFORM app_api.change_reference(administrator,association.code,'D',link,payload,NULL);
  END LOOP;

  SELECT lesson_id INTO STRICT first_part FROM app_api.save_lesson_parts(inspector,NULL,NULL,'2099-09-07','08:30','11:40',
    'лабораторная работа',-8904,-8901,ARRAY[-8901],ARRAY[-8901],ARRAY[1]);
  SELECT lesson_id INTO STRICT second_part FROM app_api.save_lesson_parts(inspector,NULL,NULL,'2099-09-07','08:30','11:40',
    'лабораторная работа',-8902,-8901,ARRAY[-8901],ARRAY[-8902],ARRAY[2]);
  IF NOT EXISTS (SELECT FROM app_api.list_schedule_details(inspector,'2099-09-07','2099-09-07')
      WHERE id=first_part AND group_parts=ARRAY[1] AND group_names LIKE '%1-я%')
     OR NOT EXISTS (SELECT FROM app_api.list_assignment_details(inspector,'schedule.groups','2099-09-07','2099-09-07')
      WHERE id=second_part AND group_parts=ARRAY[2] AND assignee_name LIKE '%2-я%')
     OR NOT EXISTS (SELECT FROM app_api.document_schedule(inspector,'documents.group',-8901,'2099-09-07','2099-09-07')
      WHERE group_names LIKE '%2-я%') THEN
    RAISE EXCEPTION 'Subgroup names or numbers were lost';
  END IF;
  BEGIN
    PERFORM app_api.save_lesson_parts(inspector,NULL,NULL,'2099-09-07','08:30','11:40',
      'лабораторная работа',-8903,-8901,ARRAY[-8901],ARRAY[-8903],ARRAY[1]);
    RAISE EXCEPTION 'One subgroup attended two lessons at once';
  EXCEPTION WHEN exclusion_violation THEN NULL; END;
  BEGIN
    PERFORM app_api.save_lesson_parts(inspector,NULL,NULL,'2099-09-07','08:30','10:05',
      'лекция',-8903,-8901,ARRAY[-8901],ARRAY[-8903],ARRAY[0]);
    RAISE EXCEPTION 'A whole group lesson bypassed the subgroup clash';
  EXCEPTION WHEN exclusion_violation THEN NULL; END;
  BEGIN
    PERFORM app_api.save_lesson_parts(administrator,NULL,NULL,'2099-09-07','12:00','15:10',
      'лабораторная работа',-8901,-8901,ARRAY[-8901],ARRAY[-8901],ARRAY[0]);
    RAISE EXCEPTION 'A whole-group lab accepted a single teacher';
  EXCEPTION WHEN check_violation THEN NULL; END;
  PERFORM app_api.save_lesson_parts(administrator,NULL,NULL,'2099-09-07','12:00','15:10',
    'лабораторная работа',-8901,-8901,ARRAY[-8901],ARRAY[-8901,-8902],ARRAY[0]);

  PERFORM app_api.change_closed_day(administrator,'2099-09-10','Test closed day',NULL);
  IF NOT EXISTS (SELECT FROM app_api.list_closed_days(administrator) WHERE day='2099-09-10') THEN
    RAISE EXCEPTION 'The closed day was not saved';
  END IF;
  BEGIN
    PERFORM app_api.save_lesson_parts(inspector,NULL,NULL,'2099-09-10','08:30','10:05',
      'лекция',-8901,-8901,ARRAY[-8901],ARRAY[-8901],ARRAY[0]);
    RAISE EXCEPTION 'A closed day accepted a lesson';
  EXCEPTION WHEN check_violation THEN NULL; END;
  PERFORM app_api.change_closed_day(administrator,'2099-09-10',NULL,'Test closed day');
  PERFORM app_api.save_schedule_term(administrator,2099,2,'2100-02-01','2100-06-30',NULL,NULL);
  IF NOT EXISTS (SELECT FROM app_api.document_periods(inspector,'documents.group',-8901)
                 WHERE kind='year' AND starts_on='2099-09-01' AND ends_on='2100-06-29') THEN
    RAISE EXCEPTION 'The academic year report bounds are missing';
  END IF;
  RESET SESSION AUTHORIZATION;
END $$;

ROLLBACK TO SAVEPOINT final_requirements;
RELEASE SAVEPOINT final_requirements;
