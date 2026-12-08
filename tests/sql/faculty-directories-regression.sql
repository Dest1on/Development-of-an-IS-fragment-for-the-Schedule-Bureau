\encoding UTF8
SAVEPOINT faculty_directories_regression;
ALTER SEQUENCE public."Кафедра_id_seq" RESTART WITH 970000;
ALTER SEQUENCE public."Специальность_id_seq" RESTART WITH 970000;

DO $$
DECLARE
  suffix text := encode(app.gen_random_bytes(8),'hex');
  pass text := encode(app.gen_random_bytes(24),'hex');
  first_faculty integer; second_faculty integer;
  first_name text := 'Directory faculty '||suffix;
  second_name text := 'Other directory faculty '||suffix;
  administrator text; inspector text; department_id integer; specialty_id integer; other_id integer;
BEGIN
  INSERT INTO public."Факультет" (id,"Название") VALUES (-970001,first_name) RETURNING id INTO first_faculty;
  INSERT INTO public."Факультет" (id,"Название") VALUES (-970002,second_name) RETURNING id INTO second_faculty;
  PERFORM app.provision_user('directory_a'||suffix,'Directory editor fixture',pass,'administrator',NULL,NULL,false);
  PERFORM app.provision_user('directory_i'||suffix,'Directory reader fixture',pass,'inspector',first_faculty,NULL,false);

  SET SESSION AUTHORIZATION schedule_bureau_client;
  SELECT token INTO STRICT administrator FROM app_api.sign_in('directory_a'||suffix,pass);
  SELECT token INTO STRICT inspector FROM app_api.sign_in('directory_i'||suffix,pass);
  IF (SELECT count(*) FROM app_api.get_menu(administrator)
      WHERE code IN ('reference.departments','reference.specialties') AND is_implemented AND can_create AND can_edit AND can_delete)<>2
     OR (SELECT count(*) FROM app_api.get_menu(inspector)
      WHERE code IN ('reference.departments','reference.specialties') AND is_implemented AND NOT (can_create OR can_edit OR can_delete))<>2 THEN
    RAISE EXCEPTION 'The directory menu entries or permissions are incorrect';
  END IF;
  department_id := app_api.save_directory(administrator,'departments',NULL,NULL,NULL,NULL,'Test department',NULL,first_faculty);
  other_id := app_api.save_directory(administrator,'departments',NULL,NULL,NULL,NULL,'Test department',NULL,second_faculty);
  specialty_id := app_api.save_directory(administrator,'specialties',NULL,NULL,NULL,NULL,'Test specialty','TEST-01',first_faculty);
  PERFORM app_api.save_directory(administrator,'specialties',NULL,NULL,NULL,NULL,'Other specialty','TEST-01',second_faculty);

  IF NOT EXISTS (SELECT FROM app_api.list_directory(inspector,'departments') WHERE id=department_id AND faculty_name=first_name)
     OR EXISTS (SELECT FROM app_api.list_directory(inspector,'departments') WHERE faculty_id<>first_faculty)
     OR EXISTS (SELECT FROM app_api.list_directory(inspector,'specialties') WHERE faculty_id<>first_faculty)
     OR NOT EXISTS (SELECT FROM app_api.list_directory(administrator,'departments') WHERE id=other_id AND faculty_name=second_name)
     OR NOT EXISTS (SELECT FROM app_api.list_directory(inspector,'specialties') WHERE id=specialty_id AND code='TEST-01') THEN
    RAISE EXCEPTION 'Directory read scope or faculty labels are incorrect';
  END IF;
  BEGIN
    PERFORM app_api.list_directory(administrator,'users');
    RAISE EXCEPTION 'An unsupported directory was accessible';
  EXCEPTION WHEN invalid_parameter_value THEN NULL; END;
  BEGIN
    PERFORM app_api.save_directory(administrator,'departments',NULL,NULL,NULL,NULL,' test DEPARTMENT ',NULL,first_faculty);
    RAISE EXCEPTION 'A duplicate department was accepted';
  EXCEPTION WHEN unique_violation THEN NULL; END;
  BEGIN
    PERFORM app_api.save_directory(administrator,'specialties',NULL,NULL,NULL,NULL,'Duplicate specialty',' test-01 ',first_faculty);
    RAISE EXCEPTION 'A duplicate specialty code was accepted';
  EXCEPTION WHEN unique_violation THEN NULL; END;
  BEGIN
    PERFORM app_api.save_directory(administrator,'specialties',NULL,NULL,NULL,NULL,'Invalid specialty',NULL,first_faculty);
    RAISE EXCEPTION 'An empty specialty code was accepted';
  EXCEPTION WHEN invalid_parameter_value THEN NULL; END;
  BEGIN
    PERFORM app_api.save_directory(inspector,'departments',NULL,NULL,NULL,NULL,'Denied department',NULL,first_faculty);
    RAISE EXCEPTION 'Inspector created a department';
  EXCEPTION WHEN insufficient_privilege THEN NULL; END;
  BEGIN
    PERFORM app_api.delete_directory(inspector,'specialties',specialty_id,'Test specialty','TEST-01',first_faculty);
    RAISE EXCEPTION 'Inspector deleted a specialty';
  EXCEPTION WHEN insufficient_privilege THEN NULL; END;

  PERFORM app_api.save_directory(administrator,'departments',department_id,'Test department',NULL,first_faculty,
    'Renamed department',NULL,second_faculty);
  PERFORM app_api.save_directory(administrator,'specialties',specialty_id,'Test specialty','TEST-01',first_faculty,
    'Renamed specialty','TEST-02',first_faculty);
  IF EXISTS (SELECT FROM app_api.list_directory(inspector,'departments') WHERE id=department_id)
     OR NOT EXISTS (SELECT FROM app_api.list_directory(administrator,'departments') WHERE id=department_id
        AND name='Renamed department' AND faculty_id=second_faculty)
     OR NOT EXISTS (SELECT FROM app_api.list_directory(inspector,'specialties') WHERE id=specialty_id
        AND name='Renamed specialty' AND code='TEST-02') THEN
    RAISE EXCEPTION 'Rename or faculty reassignment did not persist correctly';
  END IF;
  BEGIN
    PERFORM app_api.delete_directory(administrator,'departments',department_id,'Test department',NULL,first_faculty);
    RAISE EXCEPTION 'A stale department was deleted';
  EXCEPTION WHEN serialization_failure THEN NULL; END;
  BEGIN
    PERFORM app_api.save_directory(administrator,'specialties',specialty_id,'Test specialty','TEST-01',first_faculty,
      'Stale specialty','TEST-03',first_faculty);
    RAISE EXCEPTION 'A stale specialty was overwritten';
  EXCEPTION WHEN serialization_failure THEN NULL; END;

  RESET SESSION AUTHORIZATION;
  INSERT INTO public."Преподаватель" (id,"Фамилия","Имя","Код кафедры","Код должности")
  SELECT -970001,'Directory','Fixture',department_id,id FROM public."Должность" ORDER BY id LIMIT 1;
  INSERT INTO public."Учебный план" (id,"Год набора","Курс","Семестр","Количество часов","Вид занятия","Код специальности","Код дисциплины")
  SELECT -970001,2099,1,1,12,'лекция',specialty_id,id FROM public."Дисциплина" ORDER BY id LIMIT 1;
  SET SESSION AUTHORIZATION schedule_bureau_client;
  BEGIN
    PERFORM app_api.delete_directory(administrator,'departments',department_id,'Renamed department',NULL,second_faculty);
    RAISE EXCEPTION 'A department referenced by a teacher was deleted';
  EXCEPTION WHEN foreign_key_violation THEN NULL; END;
  BEGIN
    PERFORM app_api.delete_directory(administrator,'specialties',specialty_id,'Renamed specialty','TEST-02',first_faculty);
    RAISE EXCEPTION 'A specialty referenced by a study plan was deleted';
  EXCEPTION WHEN foreign_key_violation THEN NULL; END;
  BEGIN
    PERFORM app_api.save_directory(administrator,'specialties',specialty_id,'Renamed specialty','TEST-02',first_faculty,
      'Renamed specialty','TEST-02',second_faculty);
    RAISE EXCEPTION 'A specialty with a study plan was moved to a different faculty';
  EXCEPTION WHEN foreign_key_violation THEN NULL; END;
  RESET SESSION AUTHORIZATION;
  DELETE FROM public."Преподаватель" WHERE id=-970001;
  DELETE FROM public."Учебный план" WHERE id=-970001;

  SET SESSION AUTHORIZATION schedule_bureau_client;
  PERFORM app_api.delete_directory(administrator,'departments',department_id,'Renamed department',NULL,second_faculty);
  PERFORM app_api.delete_directory(administrator,'specialties',specialty_id,'Renamed specialty','TEST-02',first_faculty);
  IF EXISTS (SELECT FROM app_api.list_directory(administrator,'departments') WHERE id=department_id)
     OR EXISTS (SELECT FROM app_api.list_directory(administrator,'specialties') WHERE id=specialty_id) THEN
    RAISE EXCEPTION 'Deleted directory records are still present';
  END IF;
  RESET SESSION AUTHORIZATION;
END $$;

ROLLBACK TO SAVEPOINT faculty_directories_regression;
RELEASE SAVEPOINT faculty_directories_regression;
