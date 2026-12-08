\encoding UTF8
SAVEPOINT documents_regression;
\ir schedule-fixtures.sql
ALTER SEQUENCE public."Занятие_id_seq" RESTART WITH 974000;
ALTER SEQUENCE public."Участие групп в занятиях_id_seq" RESTART WITH 974000;
ALTER SEQUENCE public."Проведение занятий_id_seq" RESTART WITH 974000;

DO $$
DECLARE
  suffix text := encode(app.gen_random_bytes(8),'hex');
  pass text := encode(app.gen_random_bytes(24),'hex');
  own_faculty integer := app.group_faculty(-8901);
  other_faculty integer := app.group_faculty(-8903);
  a text; i text; t text; mixed integer;
BEGIN
  PERFORM app.provision_user('documents_a'||suffix,'Documents administrator',pass,'administrator',NULL,NULL,false);
  PERFORM app.provision_user('documents_i'||suffix,'Documents inspector',pass,'inspector',own_faculty,NULL,false);
  PERFORM app.provision_user('documents_t'||suffix,'Documents teacher',pass,'teacher',NULL,-8901,false);

  SET SESSION AUTHORIZATION schedule_bureau_client;
  SELECT token INTO STRICT a FROM app_api.sign_in('documents_a'||suffix,pass);
  SELECT token INTO STRICT i FROM app_api.sign_in('documents_i'||suffix,pass);
  SELECT token INTO STRICT t FROM app_api.sign_in('documents_t'||suffix,pass);

  SELECT lesson_id INTO STRICT mixed FROM app_api.save_lesson(a,NULL,NULL,'2099-09-07','08:30','10:05','семинар',
      -8901,-8901,ARRAY[-8901,-8903],ARRAY[-8901,-8902]);
  PERFORM app_api.save_lesson(a,NULL,NULL,'2099-09-07','10:05','11:40','лекция',
      -8902,-8901,ARRAY[-8901],ARRAY[-8902]);

  IF (SELECT count(*) FROM app_api.get_menu(a) WHERE code LIKE 'documents.%' AND is_implemented)<>4
     OR (SELECT count(*) FROM app_api.list_lesson_assignments(a,'schedule.groups','2099-09-07','2099-09-07') WHERE id=mixed)<>2
     OR (SELECT count(*) FROM app_api.list_lesson_assignments(a,'schedule.teachers','2099-09-07','2099-09-07') WHERE id=mixed)<>2
     OR EXISTS (SELECT FROM app_api.list_lesson_assignments(i,'schedule.groups','2099-09-07','2099-09-07')
                WHERE id=mixed AND (assignee_id<>-8901 OR editable))
     OR (SELECT array_agg(assignee_id) FROM app_api.list_lesson_assignments(t,'schedule.teachers','2099-09-07','2099-09-07'))
                IS DISTINCT FROM ARRAY[-8901] THEN
    RAISE EXCEPTION 'Assignment listing or permissions are incorrect';
  END IF;
  IF (SELECT count(*) FROM app_api.document_schedule(t,'documents.group',-8901,'2099-09-07','2099-09-07'))<>2
     OR EXISTS (SELECT FROM app_api.document_schedule(t,'documents.group',-8901,'2099-09-07','2099-09-07')
                WHERE group_names<>'SCHED-G1')
     OR (SELECT count(*) FROM app_api.document_schedule(t,'documents.teacher',-8901,'2099-09-07','2099-09-07'))<>1
     OR (SELECT count(*) FROM app_api.document_schedule(i,'documents.faculty',own_faculty,'2099-09-07','2099-09-07'))<>2
     OR EXISTS (SELECT FROM app_api.document_schedule(i,'documents.faculty',own_faculty,'2099-09-07','2099-09-07')
                WHERE group_names LIKE '%SCHED-G3%')
     OR EXISTS (SELECT FROM app_api.document_schedule(a,'documents.group',-8901,'2099-09-08','2099-09-08'))
     OR (SELECT count(*) FROM app_api.document_sql_rows(t) WHERE дата='2099-09-07')<>1
     OR EXISTS (SELECT FROM app_api.document_targets(i,'documents.faculty') WHERE id<>own_faculty)
     OR EXISTS (SELECT FROM app_api.document_targets(t,'documents.teacher') WHERE id<>-8901) THEN
    RAISE EXCEPTION 'Document scope or date filtering is incorrect';
  END IF;
  BEGIN
    PERFORM app_api.document_schedule(i,'documents.faculty',other_faculty,NULL,NULL);
    RAISE EXCEPTION 'An inspector exported an out-of-scope faculty';
  EXCEPTION WHEN insufficient_privilege THEN NULL; END;
  BEGIN
    PERFORM app_api.document_targets(t,'documents.faculty');
    RAISE EXCEPTION 'An instructor could see faculty report targets';
  EXCEPTION WHEN insufficient_privilege THEN NULL; END;
  BEGIN
    PERFORM app_api.document_schedule(a,'documents.group',-8901,'2099-09-08','2099-09-07');
    RAISE EXCEPTION 'A reversed document period was accepted';
  EXCEPTION WHEN invalid_parameter_value THEN NULL; END;
  PERFORM app_api.authorize_document_export(t,'documents.group');
  PERFORM app_api.authorize_document_export(a,'documents.sql');
  RESET SESSION AUTHORIZATION;
  UPDATE app.role_menu_permissions p SET can_create=false
  FROM app.menu_items m WHERE m.menu_id=p.menu_id AND m.code='documents.sql' AND p.role_id=4;
  SET SESSION AUTHORIZATION schedule_bureau_client;
  PERFORM app_api.document_sql_rows(t);
  BEGIN
    PERFORM app_api.authorize_document_export(t,'documents.sql');
    RAISE EXCEPTION 'Export succeeded without write permission';
  EXCEPTION WHEN insufficient_privilege THEN NULL; END;
  RESET SESSION AUTHORIZATION;
END $$;

ROLLBACK TO SAVEPOINT documents_regression;
RELEASE SAVEPOINT documents_regression;
