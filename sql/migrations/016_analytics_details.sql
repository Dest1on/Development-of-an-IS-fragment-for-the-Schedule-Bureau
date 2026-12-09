\encoding UTF8
SET LOCAL search_path=pg_catalog;
DO $$
BEGIN
  IF current_database()<>'schedule_bureau_course_dev'
     OR (SELECT max(version) FROM app.schema_migrations) IS DISTINCT FROM 15 THEN
    RAISE EXCEPTION 'Analytics details require migration 015 on the development database';
  END IF;
END $$;

SET LOCAL ROLE pg_database_owner;
CREATE FUNCTION app.analytics_lessons(p_token text,p_from date,p_to date,p_faculty integer)
RETURNS TABLE(day date,starts_at time,ends_at time,kind text,room_id integer,room text,discipline text)
LANGUAGE plpgsql STABLE SET search_path=pg_catalog,pg_temp
AS $$
DECLARE
  account app.users%ROWTYPE;
BEGIN
  SELECT u.* INTO STRICT account FROM app.users u
    WHERE u.user_id=app.require_permission(p_token,'analytics.dashboard','R');
  IF p_from IS NULL OR p_to IS NULL OR NOT isfinite(p_from) OR NOT isfinite(p_to) OR p_from>p_to THEN
    RAISE EXCEPTION USING ERRCODE='22023',MESSAGE='Invalid analytics period';
  END IF;
  IF p_faculty IS NOT NULL AND (
      account.role_id=4 OR (account.role_id IN (2,3) AND p_faculty<>account.faculty_id)
  ) THEN
    RAISE EXCEPTION USING ERRCODE='42501',MESSAGE='Faculty is outside the analytics scope';
  END IF;
  RETURN QUERY
  SELECT l."Дата",l."Время начала",l."Время окончания",l."Вид занятия"::text,
    l."Код аудитории",r."Шифр аудитории"::text,d."Название"::text
  FROM public."Занятие" l
  JOIN public."Аудитория" r ON r.id=l."Код аудитории"
  JOIN public."Дисциплина" d ON d.id=l."Код дисциплины"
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
    ));
END $$;

DROP FUNCTION app_api.schedule_analytics(text,date,date,integer);
CREATE FUNCTION app_api.schedule_analytics(p_token text,p_from date,p_to date,p_faculty integer)
RETURNS TABLE(series text,label text,amount numeric,point_key text)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog,pg_temp
SET log_parameter_max_length_on_error=0
AS $$
  WITH lessons AS MATERIALIZED (
    SELECT * FROM app.analytics_lessons(p_token,p_from,p_to,p_faculty)
  ), weeks AS (
    SELECT date_trunc('week',l.day::timestamp)::date AS monday,count(*)::numeric AS amount
    FROM lessons l GROUP BY 1
  ), kinds AS (
    SELECT l.kind,count(*)::numeric AS amount FROM lessons l GROUP BY l.kind
  ), rooms AS (
    SELECT l.room_id,l.room,round(sum(extract(epoch FROM l.ends_at-l.starts_at))/3600,2) AS hours
    FROM lessons l GROUP BY l.room_id,l.room ORDER BY hours DESC,l.room,l.room_id LIMIT 8
  ), summary AS (
    SELECT 'weeks' AS series,to_char(monday,'DD.MM.YY') AS label,amount,
      to_char(monday,'YYYY-MM-DD') AS point_key,(monday-date '2000-01-01')::numeric AS sort_order FROM weeks
    UNION ALL SELECT 'kinds',kind,amount,kind,-amount FROM kinds
    UNION ALL SELECT 'rooms',room,hours,room_id::text,-hours FROM rooms
  )
  SELECT s.series,s.label,s.amount,s.point_key FROM summary s ORDER BY s.series,s.sort_order,s.label,s.point_key
$$;

CREATE FUNCTION app_api.analytics_details(p_token text,p_from date,p_to date,p_faculty integer,p_series text,p_key text)
RETURNS TABLE(day date,starts_at time,ends_at time,kind text,room text,discipline text)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog,pg_temp
SET log_parameter_max_length_on_error=0
AS $$
  SELECT l.day,l.starts_at,l.ends_at,l.kind,l.room,l.discipline
  FROM app.analytics_lessons(p_token,p_from,p_to,p_faculty) l
  WHERE CASE p_series
    WHEN 'weeks' THEN to_char(date_trunc('week',l.day::timestamp),'YYYY-MM-DD')=p_key
    WHEN 'kinds' THEN l.kind=p_key
    WHEN 'rooms' THEN l.room_id::text=p_key
    ELSE false
  END
  ORDER BY l.day,l.starts_at,l.ends_at,l.room,l.discipline,l.kind
  LIMIT 501
$$;

REVOKE ALL ON FUNCTION app.analytics_lessons(text,date,date,integer),
  app_api.schedule_analytics(text,date,date,integer),
  app_api.analytics_details(text,date,date,integer,text,text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION app_api.schedule_analytics(text,date,date,integer),
  app_api.analytics_details(text,date,date,integer,text,text) TO schedule_bureau_client;

RESET ROLE;
INSERT INTO app.schema_migrations(version) VALUES (16);
