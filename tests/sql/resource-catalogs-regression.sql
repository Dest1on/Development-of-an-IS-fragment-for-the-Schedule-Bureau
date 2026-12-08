\encoding UTF8
SAVEPOINT resource_catalogs_regression;
\ir schedule-fixtures.sql
ALTER SEQUENCE public."Занятие_id_seq" RESTART WITH 972000;
ALTER SEQUENCE public."Участие групп в занятиях_id_seq" RESTART WITH 972000;
ALTER SEQUENCE public."Проведение занятий_id_seq" RESTART WITH 972000;
ALTER SEQUENCE public."Учебная группа_id_seq" RESTART WITH 972000;
ALTER SEQUENCE public."Преподаватель_id_seq" RESTART WITH 972000;
ALTER SEQUENCE public."Дисциплина_id_seq" RESTART WITH 972000;
ALTER SEQUENCE public."Аудитория_id_seq" RESTART WITH 972000;
ALTER SEQUENCE public."Должность_id_seq" RESTART WITH 972000;
ALTER SEQUENCE public."Учёная степень_id_seq" RESTART WITH 972000;
ALTER SEQUENCE public."Форма контроля_id_seq" RESTART WITH 972000;

DO $$
DECLARE
  suffix text := encode(app.gen_random_bytes(8),'hex');
  pass text := encode(app.gen_random_bytes(24),'hex');
  a text; i text; t text;
  room_values jsonb; group_values jsonb; payload jsonb; updated jsonb;
  department text; job_position text; row_id integer; example record;
  codes text[] := ARRAY['reference.groups','reference.teachers','reference.disciplines','reference.rooms',
    'reference.positions','reference.degrees','reference.control-forms'];
BEGIN
  PERFORM app.provision_user('resource_a'||suffix,'Resource editor',pass,'administrator',NULL,NULL,false);
  PERFORM app.provision_user('resource_i'||suffix,'Resource reader',pass,'inspector',app.group_faculty(-8901),NULL,false);
  PERFORM app.provision_user('resource_t'||suffix,'Resource teacher',pass,'teacher',NULL,-8901,false);

  SET SESSION AUTHORIZATION schedule_bureau_client;
  SELECT token INTO STRICT a FROM app_api.sign_in('resource_a'||suffix,pass);
  SELECT token INTO STRICT i FROM app_api.sign_in('resource_i'||suffix,pass);
  SELECT token INTO STRICT t FROM app_api.sign_in('resource_t'||suffix,pass);
  PERFORM app_api.save_lesson(a,NULL,NULL,'2099-09-07','08:30','10:05','лекция',-8901,-8901,ARRAY[-8901],ARRAY[-8901]);

  IF (SELECT count(*) FROM app_api.get_menu(a)
       WHERE code=ANY(codes) AND is_implemented AND can_create AND can_edit AND can_delete)<>7
     OR (SELECT count(*) FROM app_api.get_menu(i)
       WHERE code=ANY(codes) AND is_implemented AND NOT (can_create OR can_edit OR can_delete))<>7
     OR (SELECT array_agg(id) FROM app_api.list_reference(t,'reference.teachers')) IS DISTINCT FROM ARRAY[-8901]
     OR (SELECT array_agg(id) FROM app_api.list_reference(t,'reference.groups')) IS DISTINCT FROM ARRAY[-8901]
     OR (SELECT array_agg(id) FROM app_api.list_reference(t,'reference.rooms')) IS DISTINCT FROM ARRAY[-8901]
     OR (SELECT array_agg(id) FROM app_api.list_reference(t,'reference.disciplines')) IS DISTINCT FROM ARRAY[-8901]
     OR EXISTS (SELECT FROM app_api.list_reference(i,'reference.groups') WHERE id=-8903)
     OR NOT EXISTS (SELECT FROM app_api.list_reference(i,'reference.groups') WHERE id=-8901 AND labels->>'Факультет' IS NOT NULL)
     OR NOT EXISTS (SELECT FROM app_api.list_reference(a,'reference.teachers')
        WHERE id=-8901 AND labels->>'Код кафедры' IS NOT NULL AND labels->>'Код должности' IS NOT NULL) THEN
    RAISE EXCEPTION 'Resource scope, menu or lookup labels are incorrect';
  END IF;
  SELECT value INTO department FROM app_api.reference_options(a,'reference.teachers')
  WHERE field='Код кафедры' ORDER BY value LIMIT 1;
  SELECT value INTO job_position FROM app_api.reference_options(a,'reference.teachers')
  WHERE field='Код должности' ORDER BY value LIMIT 1;
  IF department IS NULL OR job_position IS NULL OR
     NOT EXISTS (SELECT FROM app_api.reference_options(a,'reference.teachers') WHERE field='Учёное звание') THEN
    RAISE EXCEPTION 'The teacher form lookup lists are incomplete';
  END IF;
  BEGIN
    PERFORM app_api.reference_options(t,'reference.teachers');
    RAISE EXCEPTION 'Teacher unexpectedly obtained reference editing options';
  EXCEPTION WHEN insufficient_privilege THEN NULL; END;
  BEGIN
    PERFORM app_api.change_reference(i,'reference.rooms','W',NULL,NULL,
      '{"Шифр аудитории":"RESOURCE","Количество посадочных мест":"50","Назначение":"Test"}');
    RAISE EXCEPTION 'Inspector unexpectedly created a room';
  EXCEPTION WHEN insufficient_privilege THEN NULL; END;
  BEGIN
    PERFORM app_api.list_reference(a,'reference.faculties');
    RAISE EXCEPTION 'Unexpected catalog reached a different table';
  EXCEPTION WHEN invalid_parameter_value THEN NULL; END;

  SELECT row_values INTO STRICT group_values FROM app_api.list_reference(a,'reference.groups') WHERE id=-8901;
  SELECT row_values INTO STRICT room_values FROM app_api.list_reference(a,'reference.rooms') WHERE id=-8901;
  BEGIN
    PERFORM app_api.change_reference(a,'reference.groups','E',-8901,group_values,
      group_values||'{"Шифр группы":" sched-g2 "}'::jsonb);
    RAISE EXCEPTION 'A duplicate group code was accepted';
  EXCEPTION WHEN unique_violation THEN NULL; END;
  BEGIN
    PERFORM app_api.change_reference(a,'reference.groups','E',-8901,group_values,
      group_values||'{"Год набора":"2098"}'::jsonb);
    RAISE EXCEPTION 'An incompatible enrollment year was accepted';
  EXCEPTION WHEN check_violation THEN NULL; END;
  BEGIN
    PERFORM app_api.change_reference(a,'reference.groups','E',-8901,group_values,
      group_values||'{"Количество студентов":"101"}'::jsonb);
    RAISE EXCEPTION 'A group was allowed to exceed its room capacity';
  EXCEPTION WHEN check_violation THEN NULL; END;
  BEGIN
    PERFORM app_api.change_reference(a,'reference.rooms','E',-8901,room_values,
      room_values||'{"Количество посадочных мест":"9"}'::jsonb);
    RAISE EXCEPTION 'A room capacity below the scheduled enrollment was accepted';
  EXCEPTION WHEN check_violation THEN NULL; END;
  BEGIN
    PERFORM app_api.change_reference(a,'reference.rooms','D',-8901,room_values,NULL);
    RAISE EXCEPTION 'A room with a scheduled lesson was deleted';
  EXCEPTION WHEN foreign_key_violation THEN NULL; END;
  BEGIN
    PERFORM app_api.change_reference(a,'reference.disciplines','W',NULL,NULL,'{"Название":"Not editable","id":"-42"}');
    RAISE EXCEPTION 'Unexpected write fields were accepted';
  EXCEPTION WHEN invalid_parameter_value THEN NULL; END;

  FOR example IN SELECT * FROM (VALUES
    ('reference.groups','{"Шифр группы":"RESOURCE-G","Год набора":"2099","Количество студентов":"23"}'::jsonb,
      '{"Количество студентов":"24"}'::jsonb),
    ('reference.teachers',jsonb_build_object('Фамилия','Resource','Имя','Teacher','Отчество',NULL,
      'Учёное звание',NULL,'Код кафедры',department,'Код должности',job_position),'{"Фамилия":"Resource edited"}'),
    ('reference.rooms','{"Шифр аудитории":"RESOURCE-R","Количество посадочных мест":"52","Назначение":"Test"}',
      '{"Назначение":"Updated test"}'),
    ('reference.disciplines','{"Название":"Resource discipline"}','{"Название":"Edited discipline"}'),
    ('reference.positions','{"Название":"Resource position"}','{"Название":"Edited position"}'),
    ('reference.degrees','{"Название":"Resource degree"}','{"Название":"Edited degree"}'),
    ('reference.control-forms','{"Название":"Resource control"}','{"Название":"Edited control"}')
  ) examples(code,initial,changes) LOOP
    row_id := app_api.change_reference(a,example.code,'W',NULL,NULL,example.initial);
    SELECT row_values INTO STRICT payload FROM app_api.list_reference(a,example.code) WHERE id=row_id;
    IF payload IS DISTINCT FROM example.initial THEN
      RAISE EXCEPTION 'Unexpected values after adding %',example.code;
    END IF;
    PERFORM app_api.change_reference(a,example.code,'E',row_id,payload,payload||example.changes);
    SELECT row_values INTO STRICT updated FROM app_api.list_reference(a,example.code) WHERE id=row_id;
    IF updated IS DISTINCT FROM (payload||example.changes) THEN
      RAISE EXCEPTION 'Update was lost in %',example.code;
    END IF;
    BEGIN
      PERFORM app_api.change_reference(a,example.code,'D',row_id,payload,NULL);
      RAISE EXCEPTION 'A stale row was deleted in %',example.code;
    EXCEPTION WHEN serialization_failure THEN NULL; END;
    PERFORM app_api.change_reference(a,example.code,'D',row_id,updated,NULL);
    IF EXISTS (SELECT FROM app_api.list_reference(a,example.code) WHERE id=row_id) THEN
      RAISE EXCEPTION 'A deleted row in % is still visible',example.code;
    END IF;
  END LOOP;
  RESET SESSION AUTHORIZATION;
END $$;

ROLLBACK TO SAVEPOINT resource_catalogs_regression;
RELEASE SAVEPOINT resource_catalogs_regression;
