\encoding UTF8
SET LOCAL search_path=pg_catalog;
DO $$
BEGIN
  IF current_database() <> 'schedule_bureau_course_dev'
     OR (SELECT array_agg(version ORDER BY version) FROM app.schema_migrations)
        IS DISTINCT FROM ARRAY[1,2,3,4] THEN
    RAISE EXCEPTION 'Analytics requires the development database at migration 004';
  END IF;
END $$;

GRANT SELECT ("Шифр аудитории") ON public."Аудитория" TO pg_database_owner;

SET LOCAL ROLE pg_database_owner;

CREATE FUNCTION app_api.schedule_analytics(p_token text, p_from date, p_to date, p_faculty integer)
RETURNS TABLE(series text, label text, amount numeric)
LANGUAGE plpgsql STABLE SECURITY DEFINER
SET search_path=pg_catalog,pg_temp SET log_parameter_max_length_on_error=0
AS $$
DECLARE
  actor bigint := app.require_permission(p_token,'analytics.dashboard','R');
  account app.users%ROWTYPE;
BEGIN
  IF p_from IS NULL OR p_to IS NULL OR p_from > p_to THEN
    RAISE EXCEPTION USING ERRCODE='22023', MESSAGE='Invalid analytics period';
  END IF;

  SELECT * INTO STRICT account FROM app.users WHERE user_id=actor;
  IF p_faculty IS NOT NULL AND (
      account.role_id=4 OR (account.role_id IN (2,3) AND p_faculty<>account.faculty_id)
  ) THEN
    RAISE EXCEPTION USING ERRCODE='42501', MESSAGE='Faculty is outside the analytics scope';
  END IF;

  RETURN QUERY
  WITH visible_lessons AS (
    SELECT l."Дата" AS day, l."Вид занятия"::text AS kind, l."Код аудитории" AS room_id,
           extract(epoch FROM l."Время окончания" - l."Время начала") / 60 AS minutes
    FROM public."Занятие" l
    WHERE l."Дата" BETWEEN p_from AND p_to
      AND (
        account.role_id=1
        OR (account.role_id IN (2,3) AND EXISTS (
          SELECT FROM public."Участие групп в занятиях" g
          WHERE g."Код занятия"=l.id AND app.group_faculty(g."Код группы")=account.faculty_id
        ))
        OR (account.role_id=4 AND EXISTS (
          SELECT FROM public."Проведение занятий" t
          WHERE t."Код занятия"=l.id AND t."Код преподавателя"=account.teacher_id
        ))
      )
      AND (p_faculty IS NULL OR EXISTS (
        SELECT FROM public."Участие групп в занятиях" g
        WHERE g."Код занятия"=l.id AND app.group_faculty(g."Код группы")=p_faculty
      ))
  ), weeks AS (
    SELECT date_trunc('week', day::timestamp)::date AS week_start, count(*)::numeric AS total
    FROM visible_lessons GROUP BY 1
  ), kinds AS (
    SELECT kind, count(*)::numeric AS total
    FROM visible_lessons GROUP BY kind
  ), rooms AS (
    SELECT (a."Шифр аудитории"::text) AS room, round(sum(l.minutes) / 60, 2) AS hours
    FROM visible_lessons l JOIN public."Аудитория" a ON a.id=l.room_id
    GROUP BY a.id, a."Шифр аудитории"
    ORDER BY hours DESC, room, a.id
    LIMIT 8
  ), summary AS (
    SELECT 'weeks' AS chart, to_char(week_start,'DD.MM.YY') AS caption, total AS value,
           (week_start - date '2000-01-01')::numeric AS position FROM weeks
    UNION ALL SELECT 'kinds', kind, total, -total FROM kinds
    UNION ALL SELECT 'rooms', room, hours, -hours FROM rooms
  )
  SELECT chart, caption, value FROM summary ORDER BY chart, position, caption;
END $$;

REVOKE ALL ON FUNCTION app_api.schedule_analytics(text,date,date,integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION app_api.schedule_analytics(text,date,date,integer) TO schedule_bureau_client;

UPDATE app.menu_items SET is_implemented=true WHERE code='analytics.dashboard';
RESET ROLE;
INSERT INTO app.schema_migrations(version) VALUES (5);
