\encoding UTF8
SET LOCAL search_path = pg_catalog;
DO $$
BEGIN
  IF current_database() <> 'schedule_bureau_course_dev' THEN
    RAISE EXCEPTION 'Migration requires schedule_bureau_course_dev';
  END IF;
END $$;

CREATE SCHEMA app AUTHORIZATION pg_database_owner;
CREATE SCHEMA app_api AUTHORIZATION pg_database_owner;
REVOKE ALL ON SCHEMA app, app_api FROM PUBLIC;
GRANT USAGE ON SCHEMA app_api TO chief, inspector, reader;
GRANT REFERENCES (id) ON public."Факультет" TO pg_database_owner;

SET LOCAL ROLE pg_database_owner;
CREATE TABLE app.schema_migrations (
  version integer PRIMARY KEY,
  applied_at timestamptz NOT NULL DEFAULT clock_timestamp()
);
CREATE TABLE app.schedule_write_gate (
  singleton boolean PRIMARY KEY CHECK (singleton),
  generation bigint NOT NULL DEFAULT 0
);
INSERT INTO app.schedule_write_gate(singleton) VALUES (true);

CREATE TABLE app.schedule_inspector_faculties (
  login_role name NOT NULL,
  faculty_id integer NOT NULL REFERENCES public."Факультет"(id),
  PRIMARY KEY (login_role,faculty_id)
);
CREATE TABLE app.schedule_terms (
  cohort smallint NOT NULL,
  semester smallint NOT NULL CHECK (semester BETWEEN 1 AND 12),
  starts_on date NOT NULL,
  ends_before date NOT NULL CHECK (ends_before > starts_on),
  PRIMARY KEY (cohort,semester)
);
CREATE TABLE app.schedule_closed_days (
  day date PRIMARY KEY,
  reason text NOT NULL CHECK (length(btrim(reason))>0)
);
RESET ROLE;

ALTER TABLE public."Занятие" ADD COLUMN "Версия" bigint NOT NULL DEFAULT 0 CHECK ("Версия">=0);
GRANT SELECT,INSERT,UPDATE ON public."Занятие" TO pg_database_owner;
GRANT SELECT,INSERT,DELETE ON public."Участие групп в занятиях",public."Проведение занятий" TO pg_database_owner;
GRANT SELECT (id,"Количество посадочных мест") ON public."Аудитория" TO pg_database_owner;
GRANT SELECT (id,"Год набора","Количество студентов") ON public."Учебная группа" TO pg_database_owner;
GRANT SELECT (id,"Название") ON public."Факультет" TO pg_database_owner;
GRANT SELECT (id,"Код факультета") ON public."Специальность" TO pg_database_owner;
GRANT SELECT (id,"Год набора","Семестр","Код специальности","Код дисциплины","Вид занятия")
  ON public."Учебный план" TO pg_database_owner;
GRANT SELECT ("Код группы","Код плана") ON public."Обучение групп" TO pg_database_owner;
GRANT SELECT (id) ON public."Преподаватель",public."Дисциплина" TO pg_database_owner;
GRANT USAGE ON SEQUENCE public."Занятие_id_seq",public."Участие групп в занятиях_id_seq",
  public."Проведение занятий_id_seq" TO pg_database_owner;

INSERT INTO app.schema_migrations(version) VALUES (1);
