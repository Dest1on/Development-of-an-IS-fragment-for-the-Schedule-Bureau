\encoding UTF8
BEGIN;
SELECT lesson_id FROM app_api.save_lesson(NULL,NULL,:'test_day','08:30','10:05','лекция',
  -8901,-8901,ARRAY[-8901],ARRAY[-8901]);
SELECT pg_sleep(7);
COMMIT;
\echo WRITER_COMMITTED
