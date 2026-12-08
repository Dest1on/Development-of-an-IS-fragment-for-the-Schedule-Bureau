\encoding UTF8
DO $$
BEGIN
  IF current_database() <> 'schedule_bureau_course_dev' THEN
    RAISE EXCEPTION 'Test cleanup requires schedule_bureau_course_dev';
  END IF;
END $$;

ALTER TABLE public."Участие групп в занятиях" DISABLE TRIGGER trg_schedule_api_only;
ALTER TABLE public."Проведение занятий" DISABLE TRIGGER trg_schedule_api_only;
ALTER TABLE public."Занятие" DISABLE TRIGGER trg_schedule_api_only;
DELETE FROM public."Участие групп в занятиях" g USING public."Занятие" z
WHERE g."Код занятия"=z.id AND z."Код дисциплины"=-8901 AND z."Дата" BETWEEN '2099-09-14' AND '2099-09-16';
DELETE FROM public."Проведение занятий" t USING public."Занятие" z
WHERE t."Код занятия"=z.id AND z."Код дисциплины"=-8901 AND z."Дата" BETWEEN '2099-09-14' AND '2099-09-16';
DELETE FROM public."Занятие" WHERE "Код дисциплины"=-8901 AND "Дата" BETWEEN '2099-09-14' AND '2099-09-16';
ALTER TABLE public."Занятие" ENABLE TRIGGER trg_schedule_api_only;
ALTER TABLE public."Проведение занятий" ENABLE TRIGGER trg_schedule_api_only;
ALTER TABLE public."Участие групп в занятиях" ENABLE TRIGGER trg_schedule_api_only;
DELETE FROM app.schedule_closed_days WHERE day='2099-09-09' AND reason='Test closure';
DELETE FROM app.schedule_terms WHERE cohort=2099 AND semester=1 AND starts_on='2099-09-01' AND ends_before='2099-10-01';
DELETE FROM public."Обучение групп" WHERE "Код группы" IN (-8901,-8902,-8903);
DELETE FROM public."Учебный план" WHERE "Год набора"=2099 AND "Код дисциплины"=-8901;
DELETE FROM public."Учебная группа" WHERE id IN (-8901,-8902,-8903) AND "Шифр группы" LIKE 'SCHED-G%';
DELETE FROM public."Преподаватель" WHERE id IN (-8901,-8902,-8903) AND "Фамилия"='Schedule' AND "Имя"='Test';
DELETE FROM public."Аудитория" WHERE id IN (-8901,-8902,-8903,-8904) AND "Шифр аудитории" LIKE 'SCHED-T%';
DELETE FROM public."Дисциплина" WHERE (id=-8901 AND "Название"='Schedule test discipline')
  OR (id=-8902 AND "Название"='Schedule test mismatch');
