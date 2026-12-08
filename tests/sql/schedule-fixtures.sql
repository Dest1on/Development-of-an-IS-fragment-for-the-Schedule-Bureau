\encoding UTF8
DO $$
BEGIN
  IF current_database() <> 'schedule_bureau_course_dev' THEN
    RAISE EXCEPTION 'Test fixture requires schedule_bureau_course_dev';
  END IF;
END $$;

INSERT INTO public."Дисциплина" (id,"Название") VALUES (-8901,'Schedule test discipline'),(-8902,'Schedule test mismatch');
INSERT INTO public."Аудитория" (id,"Шифр аудитории","Количество посадочных мест","Назначение") VALUES
  (-8901,'SCHED-T1',100,'Test'),(-8902,'SCHED-T2',100,'Test'),(-8903,'SCHED-T3',100,'Test'),(-8904,'SCHED-T4',5,'Test');
INSERT INTO public."Учебная группа" (id,"Шифр группы","Год набора","Количество студентов") VALUES
  (-8901,'SCHED-G1',2099,10),(-8902,'SCHED-G2',2099,10),(-8903,'SCHED-G3',2099,10);
INSERT INTO public."Преподаватель" (id,"Фамилия","Имя","Код кафедры","Код должности")
SELECT x,'Schedule','Test',t."Код кафедры",t."Код должности"
FROM (SELECT "Код кафедры","Код должности" FROM public."Преподаватель" ORDER BY id LIMIT 1) t
CROSS JOIN unnest(ARRAY[-8901,-8902,-8903]) x;

WITH specialties AS (
  SELECT min(id) AS id,row_number() OVER (ORDER BY "Код факультета") AS n
  FROM public."Специальность" GROUP BY "Код факультета"
)
INSERT INTO public."Учебный план" (id,"Год набора","Курс","Семестр","Количество часов","Вид занятия","Код специальности","Код дисциплины")
SELECT -8900-(n*10+k.rank),2099,1,1,12,k.kind,s.id,-8901
FROM specialties s CROSS JOIN (VALUES (1,'лекция'::public."вид_занятия"),
  (2,'семинар'::public."вид_занятия"),(3,'лабораторная работа'::public."вид_занятия")) k(rank,kind)
WHERE s.n<=2;

INSERT INTO public."Обучение групп" (id,"Код группы","Код плана")
SELECT -8900-row_number() OVER (ORDER BY g.id,p.id),g.id,p.id
FROM public."Учебная группа" g CROSS JOIN public."Учебный план" p
WHERE (g.id IN (-8901,-8902) AND p.id BETWEEN -8913 AND -8911)
   OR (g.id=-8903 AND p.id BETWEEN -8923 AND -8921);

INSERT INTO app.schedule_terms VALUES (2099,1,'2099-09-01','2099-10-01');
INSERT INTO app.schedule_closed_days VALUES ('2099-09-09','Test closure');
