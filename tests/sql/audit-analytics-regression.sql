\encoding UTF8
SAVEPOINT audit_analytics_regression;
\ir schedule-fixtures.sql

DO $$
DECLARE
  suffix text := encode(app.gen_random_bytes(8),'hex');
  password text := encode(app.gen_random_bytes(24),'hex');
  other_password text := encode(app.gen_random_bytes(24),'hex');
  admin_login text := 'audit-admin-'||suffix;
  teacher_login text := 'audit-teacher-'||suffix;
  admin_token text;
  teacher_token text;
  faculty_key integer;
  start_at timestamptz := clock_timestamp();
  room_key text;
BEGIN
  PERFORM app.provision_user(admin_login,'Audit administrator',password,'administrator',NULL,NULL,false);
  PERFORM app.provision_user(teacher_login,'Audit instructor',password,'teacher',NULL,-8901,false);
  PERFORM app_api.sign_in(admin_login,other_password);
  SELECT s.token INTO STRICT admin_token FROM app_api.sign_in(admin_login,password) s;
  SELECT s.token INTO STRICT teacher_token FROM app_api.sign_in(teacher_login,password) s;

  IF NOT EXISTS (SELECT FROM app_api.get_menu(admin_token) WHERE code='account.audit' AND can_read)
    OR EXISTS (SELECT FROM app_api.get_menu(teacher_token) WHERE code='account.audit')
    OR has_table_privilege('schedule_bureau_client','app.audit_events','SELECT,INSERT,UPDATE,DELETE') THEN
    RAISE EXCEPTION 'The audit log permissions are incorrect';
  END IF;
  BEGIN
    PERFORM app_api.list_audit(teacher_token,start_at,clock_timestamp());
    RAISE EXCEPTION 'The instructor was able to read the audit log';
  EXCEPTION WHEN insufficient_privilege THEN NULL; END;

  faculty_key:=app_api.save_faculty(admin_token,NULL,NULL,'Audit test faculty '||suffix);
  PERFORM app_api.save_faculty(admin_token,faculty_key,'Audit test faculty '||suffix,'Audit edited faculty '||suffix);
  PERFORM app_api.delete_faculty(admin_token,faculty_key,'Audit edited faculty '||suffix);
  PERFORM app_api.record_failed_operation(admin_token,'reference.faculties','23505');

  PERFORM app_api.save_lesson(admin_token,NULL,NULL,'2099-09-07','08:30','10:05','лекция',
    -8901,-8901,ARRAY[-8901],ARRAY[-8901]);
  SELECT a.point_key INTO STRICT room_key FROM app_api.schedule_analytics(
    teacher_token,'2099-09-07','2099-09-07',NULL) a WHERE a.series='rooms';
  IF (SELECT count(*) FROM app_api.analytics_details(teacher_token,'2099-09-07','2099-09-07',NULL,'rooms',room_key))<>1
    OR NOT EXISTS (
      SELECT FROM app_api.analytics_details(admin_token,'2099-09-07','2099-09-07',NULL,'weeks','2099-09-07')
      WHERE day=date '2099-09-07' AND kind='лекция'
    ) OR EXISTS (
      SELECT FROM app_api.analytics_details(teacher_token,'2099-09-07','2099-09-07',NULL,'rooms','0')
    ) THEN
    RAISE EXCEPTION 'Analytics breakdown did not match the selected point';
  END IF;
  BEGIN
    PERFORM app_api.analytics_details(teacher_token,'2099-09-07','2099-09-07',1,'rooms',room_key);
    RAISE EXCEPTION 'The instructor could request faculty-level drill-down';
  EXCEPTION WHEN insufficient_privilege THEN NULL; END;

  IF app_api.change_password(teacher_token,password,other_password)<>'changed' THEN
    RAISE EXCEPTION 'Cannot change the test instructor password';
  END IF;
  SELECT s.token INTO STRICT teacher_token FROM app_api.sign_in(teacher_login,other_password) s;
  PERFORM app_api.sign_out(teacher_token);

  IF (SELECT count(DISTINCT e.action) FROM app_api.list_audit(admin_token,start_at,clock_timestamp()) e
      WHERE e.actor_login=admin_login AND e.record_key=faculty_key::text AND e.action IN ('insert','update','delete'))<>3
    OR NOT EXISTS (SELECT FROM app_api.list_audit(admin_token,start_at,clock_timestamp()) e
      WHERE e.actor_login=admin_login AND e.action='login' AND e.result='failure')
    OR NOT EXISTS (SELECT FROM app_api.list_audit(admin_token,start_at,clock_timestamp()) e
      WHERE e.actor_login=admin_login AND e.action='operation' AND e.error_code='23505')
    OR (SELECT count(DISTINCT e.action) FROM app_api.list_audit(admin_token,start_at,clock_timestamp()) e
      WHERE e.actor_login=teacher_login AND e.action IN ('password','logout') AND e.result='success')<>2 THEN
    RAISE EXCEPTION 'The audit log did not record the expected actions';
  END IF;
END $$;

ROLLBACK TO SAVEPOINT audit_analytics_regression;
RELEASE SAVEPOINT audit_analytics_regression;
