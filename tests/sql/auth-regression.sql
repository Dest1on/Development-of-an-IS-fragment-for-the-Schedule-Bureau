\encoding UTF8
SAVEPOINT auth_regression;
\ir schedule-fixtures.sql
ALTER SEQUENCE public."Занятие_id_seq" RESTART WITH 910000;
ALTER SEQUENCE public."Участие групп в занятиях_id_seq" RESTART WITH 910000;
ALTER SEQUENCE public."Проведение занятий_id_seq" RESTART WITH 910000;

DO $$
DECLARE
  uid bigint; inactive_id bigint; suffix text := encode(app.gen_random_bytes(8),'hex');
  pass text := encode(app.gen_random_bytes(24),'hex');
  new_pass text := encode(app.gen_random_bytes(24),'hex');
  a text; i text; m text; t text; fresh text; other text; forced text;
  check_id integer; saved_id integer; reported_faculty integer;
  assigned integer := app.group_faculty(-8901);
  excluded integer := app.group_faculty(-8903);
  teacher_record integer := -8901;
  total_faculties integer := (SELECT count(*) FROM public."Факультет");
  document_menu_count integer := (SELECT count(*) FROM app.menu_items WHERE code='documents.sql');
  audit_menu_count integer := (SELECT count(*) FROM app.menu_items WHERE code='account.audit');
  admin_menu_count integer;
BEGIN
  PERFORM app.provision_user('a'||suffix,'Admin fixture',pass,'administrator',NULL,NULL,false);
  PERFORM app.provision_user('i'||suffix,'Inspector fixture',pass,'inspector',assigned,NULL,false);
  PERFORM app.provision_user('m'||suffix,'Methodist fixture',pass,'methodist',excluded,NULL,false);
  PERFORM app.provision_user('t'||suffix,'Teacher fixture',pass,'teacher',NULL,teacher_record,false);
  inactive_id := app.provision_user('x'||suffix,'Inactive fixture',pass,'administrator',NULL,NULL,false);
  uid := app.provision_user('f'||suffix,'First login fixture',pass,'administrator',NULL,NULL,true);
  UPDATE app.users SET is_active=false WHERE user_id=inactive_id;

  IF (SELECT count(DISTINCT password_hash) FROM app.users
      WHERE login=ANY(ARRAY['a'||suffix,'i'||suffix,'m'||suffix,'t'||suffix,'x'||suffix,'f'||suffix]))<>6
     OR EXISTS (SELECT FROM app.users WHERE password_hash=pass) THEN
    RAISE EXCEPTION 'Passwords must use distinct salts and hashes';
  END IF;
  IF (SELECT count(*) FROM app.menu_items WHERE parent_id IS NULL)<>6
    OR (SELECT count(*) FROM app.menu_items WHERE parent_id IS NOT NULL)<>28+document_menu_count+audit_menu_count
    OR (SELECT count(*) FROM app.role_menu_permissions)<>112+4*document_menu_count+audit_menu_count THEN
    RAISE EXCEPTION 'The approved menu and rights matrix were not seeded';
  END IF;

  SET SESSION AUTHORIZATION schedule_bureau_client;
  IF has_schema_privilege(current_user,'app','USAGE')
     OR EXISTS (SELECT FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
       WHERE n.nspname IN ('public','app') AND c.relkind IN ('r','v','m','p')
           AND has_table_privilege(current_user,c.oid,'SELECT,INSERT,UPDATE,DELETE,TRUNCATE'))
     OR EXISTS (SELECT FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
       WHERE n.nspname IN ('public','app') AND c.relkind IN ('r','v','m','p')
           AND has_any_column_privilege(current_user,c.oid,'SELECT,INSERT,UPDATE,REFERENCES')) THEN
    RAISE EXCEPTION 'Client role can bypass its API';
  END IF;
  IF has_function_privilege(current_user,'app_api.list_faculties()','EXECUTE')
     OR has_function_privilege(current_user,
       'app_api.save_lesson(integer,bigint,date,time,time,public."вид_занятия",integer,integer,integer[],integer[])','EXECUTE') THEN
    RAISE EXCEPTION 'Client role can use the legacy or diagnostic APIs';
  END IF;
  BEGIN
    PERFORM 1 FROM app.users;
    RAISE EXCEPTION 'Client can access password rows directly';
  EXCEPTION WHEN insufficient_privilege THEN NULL; END;
  BEGIN
    PERFORM 1 FROM public."Факультет";
    RAISE EXCEPTION 'Client can access faculty rows directly';
  EXCEPTION WHEN insufficient_privilege THEN NULL; END;

  SELECT token INTO a FROM app_api.sign_in('  '||upper('a'||suffix)||'  ',pass);
  SELECT token INTO i FROM app_api.sign_in('i'||suffix,pass);
  SELECT token INTO m FROM app_api.sign_in('m'||suffix,pass);
  SELECT token INTO t FROM app_api.sign_in('t'||suffix,pass);
  SELECT token INTO forced FROM app_api.sign_in('f'||suffix,pass) WHERE must_change_password;
  IF a IS NULL OR i IS NULL OR m IS NULL OR t IS NULL OR forced IS NULL THEN
    RAISE EXCEPTION 'A valid sign-in failed';
  END IF;
  IF EXISTS (SELECT FROM app_api.sign_in('a'||suffix,new_pass))
     OR EXISTS (SELECT FROM app_api.sign_in('x'||suffix,pass))
     OR EXISTS (SELECT FROM app_api.sign_in('',''))
     OR EXISTS (SELECT FROM app_api.sign_in('missing'||suffix,pass)) THEN
    RAISE EXCEPTION 'An invalid sign-in succeeded';
  END IF;

  SELECT count(*) INTO admin_menu_count FROM app_api.get_menu(a) WHERE parent_id IS NOT NULL;
  IF admin_menu_count<>27+document_menu_count+audit_menu_count
     OR NOT EXISTS (SELECT FROM app_api.get_menu(a) WHERE code='reference.faculties' AND can_delete)
     OR EXISTS (SELECT FROM app_api.get_menu(i) WHERE code='reference.faculties' AND (can_create OR can_edit OR can_delete))
     OR NOT EXISTS (SELECT FROM app_api.get_menu(i) WHERE code='schedule.lessons' AND can_create AND can_edit AND NOT can_delete)
     OR NOT EXISTS (SELECT FROM app_api.get_menu(m) WHERE code='schedule.lessons' AND NOT can_create AND NOT can_edit)
     OR EXISTS (SELECT FROM app_api.get_menu(t) WHERE code IN ('reference.faculties','documents.faculty'))
     OR EXISTS (SELECT FROM app_api.get_menu(a) WHERE code='documents.rooms')
     OR (SELECT count(*) FROM app_api.get_menu(forced))<>3
     OR EXISTS (SELECT FROM app_api.get_menu(forced) WHERE code NOT IN ('account','account.password','account.logout')) THEN
    RAISE EXCEPTION 'Role-specific menus or first-login restrictions failed';
  END IF;

  IF (SELECT count(*) FROM app_api.list_faculties(a))<>total_faculties
     OR (SELECT array_agg(id) FROM app_api.list_faculties(i)) IS DISTINCT FROM ARRAY[assigned]
     OR (SELECT array_agg(id) FROM app_api.list_faculties(m)) IS DISTINCT FROM ARRAY[excluded] THEN
    RAISE EXCEPTION 'Faculty visibility is inconsistent with the role scope';
  END IF;
  BEGIN
    PERFORM app_api.list_faculties(t);
    RAISE EXCEPTION 'Teacher bypassed faculty permission';
  EXCEPTION WHEN insufficient_privilege THEN NULL; END;
  BEGIN
    PERFORM app_api.list_faculties(forced);
    RAISE EXCEPTION 'Mandatory password change was bypassed';
  EXCEPTION WHEN insufficient_privilege THEN NULL; END;
  BEGIN
    PERFORM app_api.get_menu(repeat('0',64));
    RAISE EXCEPTION 'Invalid token was accepted';
  EXCEPTION WHEN SQLSTATE '28000' THEN NULL; END;

  SELECT lesson_id INTO saved_id FROM app_api.save_lesson(i,NULL,NULL,'2099-09-07','08:30','10:05','лекция',
    -8901,-8901,ARRAY[-8901],ARRAY[-8901]);
  IF saved_id IS NULL THEN RAISE EXCEPTION 'Inspector could not save within assigned faculty'; END IF;
  IF to_regprocedure('app_api.schedule_analytics(text,date,date,integer)') IS NOT NULL THEN
    IF (SELECT count(*) FROM app_api.schedule_analytics(a,'2099-09-07','2099-09-07',assigned)
           WHERE amount>0) <> 3
       OR (SELECT amount FROM app_api.schedule_analytics(i,'2099-09-07','2099-09-07',NULL)
           WHERE series='weeks') IS DISTINCT FROM 1::numeric
       OR (SELECT amount FROM app_api.schedule_analytics(t,'2099-09-07','2099-09-07',NULL)
           WHERE series='weeks') IS DISTINCT FROM 1::numeric
       OR EXISTS (SELECT FROM app_api.schedule_analytics(m,'2099-09-07','2099-09-07',NULL)) THEN
      RAISE EXCEPTION 'Analytics totals or scope do not match the fixture';
    END IF;
    BEGIN
      PERFORM app_api.schedule_analytics(i,'2099-09-07','2099-09-07',excluded);
      RAISE EXCEPTION 'Inspector could query another faculty';
    EXCEPTION WHEN insufficient_privilege THEN NULL; END;
    BEGIN
      PERFORM app_api.schedule_analytics(forced,'2099-09-07','2099-09-07',NULL);
      RAISE EXCEPTION 'A first-login session could query analytics';
    EXCEPTION WHEN insufficient_privilege THEN NULL; END;
    BEGIN
      PERFORM app_api.schedule_analytics(a,'2099-09-08','2099-09-07',NULL);
      RAISE EXCEPTION 'A reversed analytics period was accepted';
    EXCEPTION WHEN invalid_parameter_value THEN NULL; END;
  END IF;
  PERFORM app_api.save_lesson(i,saved_id,0,'2099-09-07','10:05','11:40','лекция',
    -8901,-8901,ARRAY[-8902],ARRAY[-8902]);
  BEGIN
    PERFORM app_api.save_lesson(i,NULL,NULL,'2099-09-07','12:30','14:05','лекция',-8901,-8901,ARRAY[-8903],ARRAY[-8901]);
    RAISE EXCEPTION 'Inspector created a lesson outside the assigned faculty';
  EXCEPTION WHEN insufficient_privilege THEN NULL; END;
  SELECT lesson_id INTO check_id FROM app_api.save_lesson(a,NULL,NULL,'2099-09-07','14:05','15:40','лекция',
      -8901,-8901,ARRAY[-8903],ARRAY[-8901]);
  BEGIN
    PERFORM app_api.save_lesson(i,check_id,0,'2099-09-07','14:05','15:40','лекция',-8901,-8901,ARRAY[-8901],ARRAY[-8901]);
    RAISE EXCEPTION 'Inspector took over a lesson belonging to another faculty';
  EXCEPTION WHEN insufficient_privilege THEN NULL; END;
  BEGIN
    PERFORM app_api.save_lesson(m,saved_id,1,'2099-09-07','10:05','11:40','лекция',-8901,-8901,ARRAY[-8902],ARRAY[-8902]);
    RAISE EXCEPTION 'A user without E could edit a lesson';
  EXCEPTION WHEN insufficient_privilege THEN NULL; END;

  RESET SESSION AUTHORIZATION;
  UPDATE app.role_menu_permissions p SET can_delete=false
  FROM app.menu_items item WHERE item.menu_id=p.menu_id AND item.code='schedule.groups' AND p.role_id=2;
  SET SESSION AUTHORIZATION schedule_bureau_client;
  BEGIN
    PERFORM app_api.save_lesson(i,saved_id,1,'2099-09-07','10:05','11:40','лекция',-8901,-8901,ARRAY[-8901],ARRAY[-8902]);
    RAISE EXCEPTION 'Assignment removal bypassed D';
  EXCEPTION WHEN insufficient_privilege THEN NULL; END;
  SELECT token INTO other FROM app_api.sign_in('m'||suffix,pass);
  IF app_api.change_password(m,new_pass,pass||'x')<>'invalid_old'
     OR app_api.change_password(m,pass,'short')<>'invalid_new'
     OR app_api.change_password(m,pass,new_pass)<>'changed' THEN
    RAISE EXCEPTION 'Password change failed';
  END IF;
  BEGIN
    PERFORM app_api.get_menu(other);
    RAISE EXCEPTION 'Another session survived the password change';
  EXCEPTION WHEN SQLSTATE '28000' THEN NULL; END;
  BEGIN
    PERFORM app_api.get_menu(m);
    RAISE EXCEPTION 'The changing session survived the password change';
  EXCEPTION WHEN SQLSTATE '28000' THEN NULL; END;
  SELECT token,faculty_id INTO fresh,reported_faculty FROM app_api.sign_in('m'||suffix,new_pass);
  IF fresh IS NULL OR reported_faculty<>excluded OR EXISTS (SELECT FROM app_api.sign_in('m'||suffix,pass)) THEN
    RAISE EXCEPTION 'Password replacement verification failed';
  END IF;
  PERFORM app_api.sign_out(fresh);
  PERFORM app_api.sign_out(fresh);
  BEGIN
    PERFORM app_api.get_menu(fresh);
    RAISE EXCEPTION 'A revoked token remained usable';
  EXCEPTION WHEN SQLSTATE '28000' THEN NULL; END;

  RESET SESSION AUTHORIZATION;
  UPDATE app.users SET is_active=false WHERE login='i'||suffix;
  SET SESSION AUTHORIZATION schedule_bureau_client;
  BEGIN
    PERFORM app_api.get_menu(i);
    RAISE EXCEPTION 'An inactive account retained access';
  EXCEPTION WHEN SQLSTATE '28000' THEN NULL; END;
  RESET SESSION AUTHORIZATION;
  IF EXISTS (SELECT FROM app.sessions WHERE octet_length(token_hash)<>32) THEN
    RAISE EXCEPTION 'Session storage should contain only token hashes';
  END IF;
END $$;
ROLLBACK TO SAVEPOINT auth_regression;
RELEASE SAVEPOINT auth_regression;
SELECT 'APPLICATION_AUTH_SQL_TESTS_PASSED';
