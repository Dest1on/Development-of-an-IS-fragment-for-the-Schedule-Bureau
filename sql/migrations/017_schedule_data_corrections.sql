\encoding UTF8
SET LOCAL search_path=pg_catalog;
DO $$
BEGIN
  IF current_database()<>'schedule_bureau_course_dev'
     OR (SELECT max(version) FROM app.schema_migrations) IS DISTINCT FROM 16 THEN
    RAISE EXCEPTION 'Schedule corrections require migration 016 on the development database';
  END IF;
END $$;

SELECT app.lock_schedule_write();
LOCK TABLE public."Занятие",public."Участие групп в занятиях",public."Проведение занятий"
  IN SHARE ROW EXCLUSIVE MODE;

SET LOCAL ROLE pg_database_owner;

-- Keep the lesson date and participants. Preserve the start unless the new duration needs a different slot.
CREATE TEMP TABLE proposed_lesson_times ON COMMIT DROP AS
WITH lessons AS (
  SELECT z.id,z."Дата" AS day,z."Код аудитории" AS room,
    z."Дата"+z."Время начала" AS original_start,
    z."Дата"+z."Время окончания" AS original_end,
    CASE z."Вид занятия"::text
      WHEN 'лекция' THEN interval '95 minutes'
      WHEN 'семинар' THEN interval '95 minutes'
      WHEN 'лабораторная работа' THEN interval '190 minutes'
      ELSE z."Время окончания"-z."Время начала"
    END AS duration
  FROM public."Занятие" z
)
SELECT *,original_start AS proposed_start,original_start+duration AS proposed_end
FROM lessons;
CREATE INDEX ON proposed_lesson_times(day);

DO $$
DECLARE
  lesson record;
  candidate timestamp;
  corrected integer;
BEGIN
  FOR lesson IN
    SELECT p.* FROM proposed_lesson_times p WHERE p.proposed_end<>p.original_end
    ORDER BY p.duration-(p.original_end-p.original_start) DESC,p.id
  LOOP
    WITH occupied AS MATERIALIZED (
      SELECT p.proposed_start,p.proposed_end FROM proposed_lesson_times p
      WHERE p.day=lesson.day AND p.id<>lesson.id
        AND (
          p.room=lesson.room
          OR EXISTS (
            SELECT FROM public."Проведение занятий" a JOIN public."Проведение занятий" b USING ("Код преподавателя")
            WHERE a."Код занятия"=lesson.id AND b."Код занятия"=p.id
          )
          OR EXISTS (
            SELECT FROM public."Участие групп в занятиях" a JOIN public."Участие групп в занятиях" b USING ("Код группы")
            WHERE a."Код занятия"=lesson.id AND b."Код занятия"=p.id
              AND (a."Подгруппа"=0 OR b."Подгруппа"=0 OR a."Подгруппа"=b."Подгруппа")
          )
        )
    ), starts AS (
      SELECT lesson.original_start AS at
      UNION SELECT lesson.day+time '08:30'
      UNION SELECT o.proposed_end FROM occupied o
      UNION SELECT o.proposed_start-lesson.duration FROM occupied o
    )
    SELECT s.at INTO candidate FROM starts s
    WHERE s.at>=lesson.day+time '08:30' AND s.at+lesson.duration<lesson.day+interval '1 day'
      AND NOT EXISTS (
        SELECT FROM occupied o WHERE o.proposed_start<s.at+lesson.duration AND s.at<o.proposed_end
      )
    ORDER BY abs(extract(epoch FROM s.at-lesson.original_start)),s.at LIMIT 1;

    IF candidate IS NULL OR extract(isodow FROM lesson.day)=7 THEN
      RAISE EXCEPTION 'No valid same-day duration correction for lesson %',lesson.id;
    END IF;
    UPDATE proposed_lesson_times p SET proposed_start=candidate,proposed_end=candidate+lesson.duration
    WHERE p.id=lesson.id;
  END LOOP;

  UPDATE public."Занятие" z
  SET "Время начала"=p.proposed_start::time,"Время окончания"=p.proposed_end::time,"Версия"=z."Версия"+1
  FROM proposed_lesson_times p WHERE p.id=z.id
    AND (p.original_start,p.original_end) IS DISTINCT FROM (p.proposed_start,p.proposed_end);
  GET DIAGNOSTICS corrected=ROW_COUNT;
  RAISE NOTICE 'Corrected duration of % lessons',corrected;
END $$;

-- Federal holidays and applicable transfers in the academic year already configured in this database.
-- The occupied 4 November 2026 is handled separately.
WITH holidays(day,reason) AS (
  VALUES (date '2026-12-31','Перенесённый выходной'),
         (date '2027-01-01','Новогодние каникулы'),(date '2027-01-02','Новогодние каникулы'),
         (date '2027-01-03','Новогодние каникулы'),(date '2027-01-04','Новогодние каникулы'),
         (date '2027-01-05','Новогодние каникулы'),(date '2027-01-06','Новогодние каникулы'),
         (date '2027-01-07','Рождество Христово'),(date '2027-01-08','Новогодние каникулы'),
         (date '2027-02-23','День защитника Отечества'),(date '2027-03-08','Международный женский день'),
         (date '2027-05-01','Праздник Весны и Труда'),(date '2027-05-09','День Победы'),
         (date '2027-05-10','Выходной после Дня Победы'),(date '2027-06-12','День России')
)
INSERT INTO app.schedule_closed_days(day,reason)
SELECT h.day,h.reason FROM holidays h
WHERE EXISTS (SELECT FROM app.schedule_terms t WHERE h.day>=t.starts_on AND h.day<t.ends_before)
  AND NOT EXISTS (SELECT FROM public."Занятие" z WHERE z."Дата"=h.day)
ON CONFLICT(day) DO NOTHING;

RESET ROLE;
INSERT INTO app.schema_migrations(version) VALUES (17);
