\encoding UTF8
SET LOCAL search_path = pg_catalog;
DO $$
BEGIN
  IF current_database() <> 'schedule_bureau_course_dev'
     OR (SELECT array_agg(version ORDER BY version) FROM app.schema_migrations) IS DISTINCT FROM ARRAY[1,2] THEN
    RAISE EXCEPTION 'Authentication requires the development database at migrations 001–002';
  END IF;
  IF EXISTS (SELECT FROM pg_roles WHERE rolname='schedule_bureau_client') THEN
    RAISE EXCEPTION 'The dedicated technical role already exists; review it before applying';
  END IF;
END $$;

CREATE ROLE schedule_bureau_client NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE
  NOREPLICATION NOBYPASSRLS NOINHERIT;
ALTER ROLE schedule_bureau_client IN DATABASE schedule_bureau_course_dev SET log_parameter_max_length = 0;
ALTER ROLE schedule_bureau_client IN DATABASE schedule_bureau_course_dev SET log_parameter_max_length_on_error = 0;
GRANT CONNECT ON DATABASE schedule_bureau_course_dev TO schedule_bureau_client;
GRANT USAGE ON SCHEMA app_api TO schedule_bureau_client;
GRANT REFERENCES (id) ON public."Преподаватель" TO pg_database_owner;
CREATE EXTENSION pgcrypto WITH SCHEMA app;

SET LOCAL ROLE pg_database_owner;
CREATE TABLE app.roles (
  role_id smallint PRIMARY KEY,
  code text NOT NULL UNIQUE,
  label text NOT NULL
);

CREATE TABLE app.users (
  user_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  login text NOT NULL UNIQUE CHECK (login=lower(btrim(login)) AND length(login) BETWEEN 1 AND 80),
  display_name text NOT NULL CHECK (length(btrim(display_name)) BETWEEN 1 AND 160),
  password_hash text NOT NULL,
  role_id smallint NOT NULL REFERENCES app.roles,
  faculty_id integer REFERENCES public."Факультет"(id),
  teacher_id integer UNIQUE REFERENCES public."Преподаватель"(id),
  is_active boolean NOT NULL DEFAULT true,
  must_change_password boolean NOT NULL DEFAULT true,
  password_changed_at timestamptz NOT NULL DEFAULT clock_timestamp(),
  failed_attempts smallint NOT NULL DEFAULT 0 CHECK (failed_attempts BETWEEN 0 AND 4),
  locked_until timestamptz,
  CHECK (
    (role_id=1 AND faculty_id IS NULL AND teacher_id IS NULL) OR
    (role_id IN (2,3) AND faculty_id IS NOT NULL AND teacher_id IS NULL) OR
    (role_id=4 AND faculty_id IS NULL AND teacher_id IS NOT NULL)
  )
);

CREATE TABLE app.menu_items (
  menu_id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  code text NOT NULL UNIQUE,
  parent_id integer REFERENCES app.menu_items,
  caption text NOT NULL,
  sort_order integer NOT NULL,
  target_kind text NOT NULL CHECK (target_kind IN ('group','module','host')),
  module_dll text,
  entry_point text,
  is_active boolean NOT NULL DEFAULT true,
  is_implemented boolean NOT NULL DEFAULT false,
  CHECK ((target_kind='group' AND parent_id IS NULL AND module_dll IS NULL AND entry_point IS NULL)
      OR (target_kind='module' AND parent_id IS NOT NULL AND module_dll IS NOT NULL AND entry_point IS NOT NULL)
      OR (target_kind='host' AND parent_id IS NOT NULL AND module_dll IS NULL AND entry_point IS NOT NULL)),
  CHECK (parent_id IS DISTINCT FROM menu_id)
);

CREATE TABLE app.role_menu_permissions (
  role_id smallint NOT NULL REFERENCES app.roles,
  menu_id integer NOT NULL REFERENCES app.menu_items,
  can_read boolean NOT NULL DEFAULT false,
  can_create boolean NOT NULL DEFAULT false,
  can_edit boolean NOT NULL DEFAULT false,
  can_delete boolean NOT NULL DEFAULT false,
  PRIMARY KEY (role_id,menu_id),
  CHECK (can_read OR NOT (can_create OR can_edit OR can_delete))
);

CREATE TABLE app.sessions (
  token_hash bytea PRIMARY KEY CHECK (octet_length(token_hash)=32),
  user_id bigint NOT NULL REFERENCES app.users ON DELETE CASCADE,
  issued_at timestamptz NOT NULL,
  expires_at timestamptz NOT NULL CHECK (expires_at>issued_at),
  revoked_at timestamptz
);
CREATE INDEX sessions_user_idx ON app.sessions(user_id);

INSERT INTO app.roles VALUES (1,'administrator','Администратор'),(2,'inspector','Инспектор'),
  (3,'methodist','Декан или методист'),(4,'teacher','Преподаватель');

-- Menu and grants are seeded from docs/menu-and-permissions.md in version 004.

CREATE VIEW app.user_effective_menu_permissions AS
SELECT u.user_id,m.menu_id,p.can_read,p.can_create,p.can_edit,p.can_delete
FROM app.users u JOIN app.role_menu_permissions p USING (role_id)
JOIN app.menu_items m USING (menu_id)
JOIN app.menu_items parent ON parent.menu_id=m.parent_id
WHERE u.is_active AND m.is_active AND parent.is_active AND parent.target_kind='group';

CREATE FUNCTION app.provision_user(p_login text,p_display_name text,p_password text,p_role text,
  p_faculty integer,p_teacher integer,p_must_change boolean DEFAULT true) RETURNS bigint
LANGUAGE plpgsql SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
DECLARE result bigint; role_key smallint;
BEGIN
  SELECT r.role_id INTO STRICT role_key FROM app.roles r WHERE r.code=p_role;
  IF p_login IS NULL OR length(btrim(p_login)) NOT BETWEEN 1 AND 80
     OR p_display_name IS NULL OR length(btrim(p_display_name)) NOT BETWEEN 1 AND 160
     OR p_must_change IS NULL
     OR NOT ((role_key=1 AND p_faculty IS NULL AND p_teacher IS NULL)
          OR (role_key IN (2,3) AND p_faculty IS NOT NULL AND p_teacher IS NULL)
          OR (role_key=4 AND p_faculty IS NULL AND p_teacher IS NOT NULL)) THEN
    RAISE EXCEPTION USING ERRCODE='22023', MESSAGE='Invalid profile scope or identity';
  END IF;
  IF p_password IS NULL OR length(p_password)<12 OR octet_length(p_password)>72 OR btrim(p_password)='' THEN
    RAISE EXCEPTION USING ERRCODE='22023', MESSAGE='Password must have at least 12 characters and at most 72 UTF-8 bytes';
  END IF;
  INSERT INTO app.users (login,display_name,password_hash,role_id,faculty_id,teacher_id,must_change_password)
  VALUES (lower(btrim(p_login)),btrim(p_display_name),app.crypt(p_password,app.gen_salt('bf',12)),
          role_key,p_faculty,p_teacher,p_must_change)
  RETURNING user_id INTO result;
  RETURN result;
END $$;

CREATE FUNCTION app.session_user_id(p_token text) RETURNS bigint
LANGUAGE plpgsql STABLE SET search_path=pg_catalog,pg_temp
AS $$
DECLARE result bigint;
BEGIN
  IF p_token IS NOT NULL AND octet_length(p_token)=64 AND p_token COLLATE "C" ~ '^[0-9a-f]{64}$' THEN
    SELECT s.user_id INTO result FROM app.sessions s JOIN app.users u USING (user_id)
    WHERE s.token_hash=sha256(convert_to(p_token,'UTF8')) AND s.revoked_at IS NULL
      AND s.expires_at>statement_timestamp() AND u.is_active;
  END IF;
  IF result IS NULL THEN
    RAISE EXCEPTION USING ERRCODE='28000', MESSAGE='A valid application session is required';
  END IF;
  RETURN result;
END $$;

CREATE FUNCTION app.require_permission(p_token text,p_menu text,p_action text) RETURNS bigint
LANGUAGE plpgsql STABLE SET search_path=pg_catalog,pg_temp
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
  RETURN actor;
END $$;

CREATE FUNCTION app_api.sign_in(p_login text,p_password text)
RETURNS TABLE(token text, login text, display_name text, role_code text, role_label text,
              faculty_id integer, must_change_password boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp
SET log_parameter_max_length_on_error=0
AS $$
DECLARE account app.users%ROWTYPE; checked text; secret text; issued timestamptz;
BEGIN
  IF p_login IS NULL OR length(btrim(p_login)) NOT BETWEEN 1 AND 80
      OR p_password IS NULL OR octet_length(p_password) NOT BETWEEN 1 AND 72 OR btrim(p_password)='' THEN
    RETURN;
  END IF;
  SELECT u.* INTO account FROM app.users u WHERE u.login=lower(btrim(p_login)) FOR UPDATE;
  checked := app.crypt(p_password,coalesce(account.password_hash,app.gen_salt('bf',12)));
  issued := clock_timestamp();
  IF account.user_id IS NULL OR NOT account.is_active OR account.locked_until>issued THEN
    RETURN;
  END IF;
  IF checked IS DISTINCT FROM account.password_hash THEN
    UPDATE app.users u SET failed_attempts=CASE WHEN account.failed_attempts=4 THEN 0 ELSE account.failed_attempts+1 END,
      locked_until=CASE WHEN account.failed_attempts=4 THEN issued+interval '1 minute' ELSE NULL END
    WHERE u.user_id=account.user_id;
    RETURN;
  END IF;
  UPDATE app.users u SET failed_attempts=0,locked_until=NULL WHERE u.user_id=account.user_id;
  secret := encode(app.gen_random_bytes(32),'hex');
  INSERT INTO app.sessions(token_hash,user_id,issued_at,expires_at)
  VALUES (sha256(convert_to(secret,'UTF8')),account.user_id,issued,issued+interval '8 hours');
  RETURN QUERY SELECT secret,account.login,account.display_name,r.code,r.label,account.faculty_id,
    account.must_change_password FROM app.roles r WHERE r.role_id=account.role_id;
END $$;

CREATE FUNCTION app_api.sign_out(p_token text) RETURNS void
LANGUAGE sql SECURITY DEFINER SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
  UPDATE app.sessions SET revoked_at=clock_timestamp()
  WHERE octet_length(p_token)=64 AND token_hash=sha256(convert_to(p_token,'UTF8')) AND revoked_at IS NULL
$$;

CREATE FUNCTION app_api.change_password(p_token text,p_old text,p_new text) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
DECLARE actor bigint := app.require_permission(p_token,'account.password','E'); account app.users%ROWTYPE;
  changed_at timestamptz;
BEGIN
  IF p_new IS NULL OR length(p_new)<12 OR octet_length(p_new)>72 OR btrim(p_new)='' OR p_new=p_old THEN
    RETURN 'invalid_new';
  END IF;
  IF p_old IS NULL OR octet_length(p_old) NOT BETWEEN 1 AND 72 OR btrim(p_old)='' THEN RETURN 'invalid_old'; END IF;
  SELECT u.* INTO STRICT account FROM app.users u WHERE u.user_id=actor FOR UPDATE;
  PERFORM app.require_permission(p_token,'account.password','E');
  changed_at := clock_timestamp();
  IF account.locked_until>changed_at THEN RETURN 'invalid_old'; END IF;
  IF app.crypt(p_old,account.password_hash) IS DISTINCT FROM account.password_hash THEN
    UPDATE app.users u SET failed_attempts=CASE WHEN account.failed_attempts=4 THEN 0 ELSE account.failed_attempts+1 END,
      locked_until=CASE WHEN account.failed_attempts=4 THEN changed_at+interval '1 minute' ELSE NULL END
    WHERE u.user_id=actor;
    RETURN 'invalid_old';
  END IF;
  UPDATE app.users u SET password_hash=app.crypt(p_new,app.gen_salt('bf',12)),password_changed_at=changed_at,
    must_change_password=false,failed_attempts=0,locked_until=NULL WHERE u.user_id=actor;
  UPDATE app.sessions s SET revoked_at=changed_at WHERE s.user_id=actor AND s.revoked_at IS NULL;
  RETURN 'changed';
END $$;

CREATE FUNCTION app_api.get_menu(p_token text)
RETURNS TABLE(menu_id integer,parent_id integer,code text,caption text,sort_order integer,
  target_kind text,module_dll text,entry_point text,is_implemented boolean,
  can_read boolean,can_create boolean,can_edit boolean,can_delete boolean)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
DECLARE actor bigint := app.session_user_id(p_token);
BEGIN
  RETURN QUERY WITH allowed AS (
    SELECT m.*,p.can_read,p.can_create,p.can_edit,p.can_delete
    FROM app.user_effective_menu_permissions p JOIN app.menu_items m USING (menu_id)
    JOIN app.menu_items parent ON parent.menu_id=m.parent_id AND parent.target_kind='group' AND parent.is_active
    JOIN app.users u USING (user_id)
    WHERE p.user_id=actor AND p.can_read
      AND (NOT u.must_change_password OR m.code IN ('account.password','account.logout'))
  ), visible AS (
    SELECT l.menu_id,l.parent_id,l.code,l.caption,l.sort_order,l.target_kind,l.module_dll,l.entry_point,l.is_implemented,
      l.can_read,l.can_create,l.can_edit,l.can_delete FROM allowed l
    UNION ALL
    SELECT g.menu_id,g.parent_id,g.code,g.caption,g.sort_order,g.target_kind,g.module_dll,g.entry_point,true,
      false,false,false,false
    FROM app.menu_items g WHERE EXISTS (SELECT FROM allowed l WHERE l.parent_id=g.menu_id)
  )
  SELECT v.* FROM visible v ORDER BY v.sort_order,v.menu_id;
END $$;

CREATE FUNCTION app_api.list_faculties(p_token text) RETURNS TABLE(id integer,name varchar)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
DECLARE actor bigint := app.require_permission(p_token,'reference.faculties','R');
BEGIN
  RETURN QUERY SELECT f.id,f."Название" FROM app.users u JOIN public."Факультет" f
    ON (u.role_id=1 OR u.faculty_id=f.id) WHERE u.user_id=actor;
END $$;

REVOKE ALL ON FUNCTION app.provision_user(text,text,text,text,integer,integer,boolean),
  app.session_user_id(text),app.require_permission(text,text,text) FROM PUBLIC;
REVOKE ALL ON FUNCTION app_api.sign_in(text,text),app_api.sign_out(text),
  app_api.change_password(text,text,text),app_api.get_menu(text),app_api.list_faculties(text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION app_api.sign_in(text,text),app_api.sign_out(text),
  app_api.change_password(text,text,text),app_api.get_menu(text),app_api.list_faculties(text) TO schedule_bureau_client;
RESET ROLE;
INSERT INTO app.schema_migrations(version) VALUES (3);
