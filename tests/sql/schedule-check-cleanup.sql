\encoding UTF8
SELECT NOT EXISTS (SELECT FROM public."Дисциплина" WHERE id IN (-8901,-8902))
  AND NOT EXISTS (SELECT FROM app.schedule_terms WHERE cohort=2099)
  AND NOT EXISTS (SELECT FROM app.schedule_closed_days WHERE day='2099-09-09' AND reason='Test closure')
  AND NOT EXISTS (SELECT FROM public."Аудитория" WHERE id IN (-8901,-8902,-8903,-8904))
  AND NOT EXISTS (SELECT FROM public."Учебная группа" WHERE id IN (-8901,-8902,-8903))
  AND NOT EXISTS (SELECT FROM public."Преподаватель" WHERE id IN (-8901,-8902,-8903));
