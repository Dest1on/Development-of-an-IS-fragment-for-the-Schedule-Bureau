\encoding UTF8
SET LOCAL search_path=pg_catalog;
DO $$
BEGIN
  IF current_database()<>'schedule_bureau_course_dev'
     OR (SELECT max(version) FROM app.schema_migrations) IS DISTINCT FROM 14 THEN
    RAISE EXCEPTION 'User audit requires migration 014 on the development database';
  END IF;
END $$;

SET LOCAL ROLE pg_database_owner;

CREATE TABLE app.audit_events (
  event_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  happened_at timestamptz NOT NULL DEFAULT clock_timestamp(),
  actor_login text,
  action text NOT NULL CHECK (action IN ('login','logout','password','insert','update','delete','export','operation')),
  resource text NOT NULL,
  record_key text,
  result text NOT NULL CHECK (result IN ('success','failure')),
  error_code text
);
CREATE INDEX audit_events_happened_at_idx ON app.audit_events(happened_at DESC,event_id DESC);

CREATE FUNCTION app.write_audit(p_actor bigint,p_action text,p_resource text,p_key text,p_result text,p_error text)
RETURNS void LANGUAGE sql SET search_path=pg_catalog,pg_temp AS $$
  INSERT INTO app.audit_events(actor_login,action,resource,record_key,result,error_code)
  VALUES ((SELECT u.login FROM app.users u WHERE u.user_id=p_actor),
          p_action,p_resource,p_key,p_result,p_error)
$$;

CREATE OR REPLACE FUNCTION app.require_permission(p_token text,p_menu text,p_action text) RETURNS bigint
LANGUAGE plpgsql VOLATILE SET search_path=pg_catalog,pg_temp
AS $$
DECLARE actor bigint := app.session_user_id(p_token);
BEGIN
  IF NOT EXISTS (
    SELECT FROM app.user_effective_menu_permissions p
    JOIN app.menu_items m USING (menu_id) JOIN app.users u USING (user_id)
    WHERE p.user_id=actor AND m.code=p_menu
      AND (NOT u.must_change_password OR m.code IN ('account.password','account.logout'))
      AND CASE p_action WHEN 'R' THEN p.can_read WHEN 'W' THEN p.can_create
          WHEN 'E' THEN p.can_edit WHEN 'D' THEN p.can_delete ELSE false END
  ) THEN
    RAISE EXCEPTION USING ERRCODE='42501',MESSAGE='Application permission denied';
  END IF;
  IF p_action IN ('W','E','D') THEN
    PERFORM set_config('app.audit_actor',actor::text,true);
  END IF;
  RETURN actor;
END $$;

CREATE OR REPLACE FUNCTION app_api.sign_in(p_login text,p_password text)
RETURNS TABLE(token text, login text, display_name text, role_code text, role_label text,
              faculty_id integer, must_change_password boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp
SET log_parameter_max_length_on_error=0
AS $$
DECLARE account app.users%ROWTYPE; checked text; secret text; issued timestamptz;
BEGIN
  IF p_login IS NULL OR length(btrim(p_login)) NOT BETWEEN 1 AND 80
      OR p_password IS NULL OR octet_length(p_password) NOT BETWEEN 1 AND 72 OR btrim(p_password)='' THEN
    PERFORM app.write_audit(NULL,'login','Учётная запись',NULL,'failure',NULL);
    RETURN;
  END IF;
  SELECT u.* INTO account FROM app.users u WHERE u.login=lower(btrim(p_login)) FOR UPDATE;
  checked := app.crypt(p_password,coalesce(account.password_hash,app.gen_salt('bf',12)));
  issued := clock_timestamp();
  IF account.user_id IS NULL OR NOT account.is_active OR account.locked_until>issued THEN
    PERFORM app.write_audit(account.user_id,'login','Учётная запись',NULL,'failure',NULL);
    RETURN;
  END IF;
  IF checked IS DISTINCT FROM account.password_hash THEN
    UPDATE app.users u SET failed_attempts=CASE WHEN account.failed_attempts=4 THEN 0 ELSE account.failed_attempts+1 END,
      locked_until=CASE WHEN account.failed_attempts=4 THEN issued+interval '1 minute' ELSE NULL END
    WHERE u.user_id=account.user_id;
    PERFORM app.write_audit(account.user_id,'login','Учётная запись',NULL,'failure',NULL);
    RETURN;
  END IF;
  UPDATE app.users u SET failed_attempts=0,locked_until=NULL WHERE u.user_id=account.user_id;
  secret := encode(app.gen_random_bytes(32),'hex');
  INSERT INTO app.sessions(token_hash,user_id,issued_at,expires_at)
  VALUES (sha256(convert_to(secret,'UTF8')),account.user_id,issued,issued+interval '8 hours');
  PERFORM app.write_audit(account.user_id,'login','Учётная запись',NULL,'success',NULL);
  RETURN QUERY SELECT secret,account.login,account.display_name,r.code,r.label,account.faculty_id,
    account.must_change_password FROM app.roles r WHERE r.role_id=account.role_id;
END $$;

CREATE OR REPLACE FUNCTION app_api.sign_out(p_token text) RETURNS void
LANGUAGE sql SECURITY DEFINER SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
  WITH ended AS (
    UPDATE app.sessions SET revoked_at=clock_timestamp()
    WHERE octet_length(p_token)=64 AND token_hash=sha256(convert_to(p_token,'UTF8')) AND revoked_at IS NULL
    RETURNING user_id
  )
  SELECT app.write_audit(user_id,'logout','Учётная запись',NULL,'success',NULL) FROM ended
$$;

CREATE OR REPLACE FUNCTION app_api.change_password(p_token text,p_old text,p_new text) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
DECLARE actor bigint := app.require_permission(p_token,'account.password','E'); account app.users%ROWTYPE;
  changed_at timestamptz;
BEGIN
  IF p_new IS NULL OR length(p_new)<12 OR octet_length(p_new)>72 OR btrim(p_new)='' OR p_new=p_old THEN
    PERFORM app.write_audit(actor,'password','Учётная запись',NULL,'failure',NULL);
    RETURN 'invalid_new';
  END IF;
  IF p_old IS NULL OR octet_length(p_old) NOT BETWEEN 1 AND 72 OR btrim(p_old)='' THEN
    PERFORM app.write_audit(actor,'password','Учётная запись',NULL,'failure',NULL);
    RETURN 'invalid_old';
  END IF;
  SELECT u.* INTO STRICT account FROM app.users u WHERE u.user_id=actor FOR UPDATE;
  PERFORM app.require_permission(p_token,'account.password','E');
  changed_at := clock_timestamp();
  IF account.locked_until>changed_at THEN
    PERFORM app.write_audit(actor,'password','Учётная запись',NULL,'failure',NULL);
    RETURN 'invalid_old';
  END IF;
  IF app.crypt(p_old,account.password_hash) IS DISTINCT FROM account.password_hash THEN
    UPDATE app.users u SET failed_attempts=CASE WHEN account.failed_attempts=4 THEN 0 ELSE account.failed_attempts+1 END,
      locked_until=CASE WHEN account.failed_attempts=4 THEN changed_at+interval '1 minute' ELSE NULL END
    WHERE u.user_id=actor;
    PERFORM app.write_audit(actor,'password','Учётная запись',NULL,'failure',NULL);
    RETURN 'invalid_old';
  END IF;
  UPDATE app.users u SET password_hash=app.crypt(p_new,app.gen_salt('bf',12)),password_changed_at=changed_at,
    must_change_password=false,failed_attempts=0,locked_until=NULL WHERE u.user_id=actor;
  UPDATE app.sessions s SET revoked_at=changed_at WHERE s.user_id=actor AND s.revoked_at IS NULL;
  PERFORM app.write_audit(actor,'password','Учётная запись',NULL,'success',NULL);
  RETURN 'changed';
END $$;

CREATE FUNCTION app.audit_row() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp
AS $$
DECLARE
  row_data jsonb;
  actor_setting text := current_setting('app.audit_actor',true);
  actor bigint;
BEGIN
  IF TG_OP='UPDATE' AND NEW IS NOT DISTINCT FROM OLD THEN RETURN NULL; END IF;
  IF actor_setting COLLATE "C" ~ '^[0-9]{1,18}$' THEN actor:=actor_setting::bigint; END IF;
  row_data:=CASE WHEN TG_OP='DELETE' THEN to_jsonb(OLD) ELSE to_jsonb(NEW) END;
  PERFORM app.write_audit(actor,lower(TG_OP),TG_ARGV[0],
      coalesce(row_data->>'id',row_data->>'day',NULLIF(concat_ws('/',row_data->>'cohort',row_data->>'semester',
        row_data->>'Код занятия',row_data->>'Код группы',row_data->>'Код преподавателя'),'')),
      'success',NULL);
  RETURN NULL;
END $$;

RESET ROLE;
DO $$
DECLARE tracked record;
BEGIN
  FOR tracked IN
    SELECT relations.relation, relations.caption
    FROM (VALUES
      ('public."Факультет"'::regclass,'Факультеты'),('public."Кафедра"'::regclass,'Кафедры'),
      ('public."Специальность"'::regclass,'Специальности'),('public."Занятие"'::regclass,'Занятия'),
      ('public."Участие групп в занятиях"'::regclass,'Назначения групп'),
      ('public."Проведение занятий"'::regclass,'Назначения преподавателей'),
      ('app.schedule_terms'::regclass,'Учебные периоды'),
      ('app.schedule_closed_days'::regclass,'Свободные дни')
    ) AS relations(relation,caption)
    UNION
    SELECT r.source_table,m.caption FROM app.reference_catalogs r JOIN app.menu_items m USING (code)
  LOOP
    EXECUTE format('CREATE TRIGGER audit_change AFTER INSERT OR UPDATE OR DELETE ON %s
      FOR EACH ROW EXECUTE FUNCTION app.audit_row(%L)',tracked.relation,tracked.caption);
  END LOOP;
END $$;

SET LOCAL ROLE pg_database_owner;
INSERT INTO app.menu_items (code,parent_id,caption,sort_order,target_kind,module_dll,entry_point,is_implemented)
SELECT 'account.audit',menu_id,'Журнал действий',25,'module','ScheduleBureau.Support.dll','AuditPage',true
FROM app.menu_items WHERE code='account';
INSERT INTO app.role_menu_permissions(role_id,menu_id,can_read,can_create,can_edit,can_delete)
SELECT 1,menu_id,true,false,false,false FROM app.menu_items WHERE code='account.audit';

CREATE FUNCTION app_api.list_audit(p_token text,p_from timestamptz,p_until timestamptz)
RETURNS TABLE(happened_at timestamptz,actor_login text,action text,resource text,record_key text,result text,error_code text)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path=pg_catalog,pg_temp
AS $$
BEGIN
  PERFORM app.require_permission(p_token,'account.audit','R');
  IF p_from IS NULL OR p_until IS NULL OR p_from>=p_until THEN
    RAISE EXCEPTION USING ERRCODE='22023',MESSAGE='Invalid audit period';
  END IF;
  RETURN QUERY
  SELECT e.happened_at,e.actor_login,e.action,e.resource,e.record_key,e.result,e.error_code
  FROM app.audit_events e WHERE e.happened_at>=p_from AND e.happened_at<p_until
  ORDER BY e.happened_at DESC,e.event_id DESC LIMIT 1000;
END $$;

CREATE FUNCTION app_api.record_failed_operation(p_token text,p_menu text,p_state text)
RETURNS void LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp
AS $$
DECLARE actor bigint := app.require_permission(p_token,p_menu,'R');
BEGIN
  IF p_state IS NULL OR p_state COLLATE "C" !~ '^[0-9A-Z]{5}$' THEN
    RAISE EXCEPTION USING ERRCODE='22023',MESSAGE='Invalid audit error code';
  END IF;
  PERFORM app.write_audit(actor,'operation',m.caption,NULL,'failure',p_state)
  FROM app.menu_items m WHERE m.code=p_menu;
END $$;

CREATE OR REPLACE FUNCTION app_api.authorize_document_export(p_token text,p_code text)
RETURNS void LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp
SET log_parameter_max_length_on_error=0
AS $$
DECLARE actor bigint;
BEGIN
  IF p_code IS NULL OR p_code NOT IN ('documents.group','documents.faculty','documents.teacher','documents.sql') THEN
    RAISE EXCEPTION USING ERRCODE='22023',MESSAGE='Unknown document export type';
  END IF;
  PERFORM app.require_permission(p_token,p_code,'R');
  actor:=app.require_permission(p_token,p_code,'W');
  PERFORM app.write_audit(actor,'export',m.caption,NULL,'success',NULL)
    FROM app.menu_items m WHERE m.code=p_code;
END $$;

REVOKE ALL ON app.audit_events FROM PUBLIC,schedule_bureau_client;
REVOKE ALL ON FUNCTION app.write_audit(bigint,text,text,text,text,text),app.audit_row() FROM PUBLIC;
REVOKE ALL ON FUNCTION app_api.list_audit(text,timestamptz,timestamptz),
  app_api.record_failed_operation(text,text,text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION app_api.list_audit(text,timestamptz,timestamptz),
  app_api.record_failed_operation(text,text,text) TO schedule_bureau_client;

RESET ROLE;
INSERT INTO app.schema_migrations(version) VALUES (15);
