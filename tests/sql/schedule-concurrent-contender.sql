\encoding UTF8
\set VERBOSITY verbose
SELECT lesson_id FROM app_api.save_lesson(NULL,NULL,:'test_day','09:00','10:35','лекция',
  :test_room,-8901,ARRAY[:test_group],ARRAY[:test_teacher]);
