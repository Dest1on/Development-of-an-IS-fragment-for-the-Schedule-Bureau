\encoding UTF8
SAVEPOINT faculty_crud_regression;
ALTER SEQUENCE public."Факультет_id_seq" RESTART WITH 960000;

DO $$
DECLARE
  suffix text := encode(app.gen_random_bytes(8),'hex');
  pass text := encode(app.gen_random_bytes(24),'hex');
  initial text := 'Faculty test ' || suffix;
  replacement text := 'Renamed faculty test ' || suffix;
  administrator text; inspector text; faculty integer; inspector_faculty integer;
BEGIN
  SELECT min(id) INTO STRICT inspector_faculty FROM public."Факультет";
  PERFORM app.provision_user('faculty_a'||suffix,'Faculty editor fixture',pass,'administrator',NULL,NULL,false);
  PERFORM app.provision_user('faculty_i'||suffix,'Faculty reader fixture',pass,'inspector',inspector_faculty,NULL,false);

  SET SESSION AUTHORIZATION schedule_bureau_client;
  SELECT token INTO STRICT administrator FROM app_api.sign_in('faculty_a'||suffix,pass);
  SELECT token INTO STRICT inspector FROM app_api.sign_in('faculty_i'||suffix,pass);
  faculty := app_api.save_faculty(administrator,NULL,NULL,' '||initial||' ');
  IF NOT EXISTS (SELECT FROM app_api.list_faculties(administrator) WHERE id=faculty AND name=initial) THEN
    RAISE EXCEPTION 'Faculty could not be created and read';
  END IF;
  BEGIN
    PERFORM app_api.save_faculty(administrator,NULL,NULL,upper(initial));
    RAISE EXCEPTION 'Duplicate faculty was accepted';
  EXCEPTION WHEN unique_violation THEN NULL; END;
  BEGIN
    PERFORM app_api.save_faculty(administrator,NULL,NULL,'   ');
    RAISE EXCEPTION 'An empty faculty name was accepted';
  EXCEPTION WHEN invalid_parameter_value THEN NULL; END;
  BEGIN
    PERFORM app_api.save_faculty(inspector,NULL,NULL,initial||' unauthorized');
    RAISE EXCEPTION 'Inspector created a faculty';
  EXCEPTION WHEN insufficient_privilege THEN NULL; END;

  PERFORM app_api.save_faculty(administrator,faculty,initial,replacement);
  IF NOT EXISTS (SELECT FROM app_api.list_faculties(administrator) WHERE id=faculty AND name=replacement) THEN
    RAISE EXCEPTION 'Faculty rename was not saved';
  END IF;
  BEGIN
    PERFORM app_api.save_faculty(administrator,faculty,initial,'Stale rename');
    RAISE EXCEPTION 'A stale rename was accepted';
  EXCEPTION WHEN serialization_failure THEN NULL; END;
  BEGIN
    PERFORM app_api.save_faculty(inspector,faculty,replacement,initial);
    RAISE EXCEPTION 'Inspector renamed a faculty';
  EXCEPTION WHEN insufficient_privilege THEN NULL; END;
  BEGIN
    PERFORM app_api.delete_faculty(inspector,faculty,replacement);
    RAISE EXCEPTION 'Inspector deleted a faculty';
  EXCEPTION WHEN insufficient_privilege THEN NULL; END;
  BEGIN
    PERFORM app_api.delete_faculty(administrator,faculty,initial);
    RAISE EXCEPTION 'A stale delete was accepted';
  EXCEPTION WHEN serialization_failure THEN NULL; END;

  RESET SESSION AUTHORIZATION;
  INSERT INTO public."Кафедра" (id,"Название","Код факультета") VALUES (-960001,'Faculty test department',faculty);
  SET SESSION AUTHORIZATION schedule_bureau_client;
  BEGIN
    PERFORM app_api.delete_faculty(administrator,faculty,replacement);
    RAISE EXCEPTION 'A faculty referenced by a department was deleted';
  EXCEPTION WHEN foreign_key_violation THEN NULL; END;
  RESET SESSION AUTHORIZATION;
  DELETE FROM public."Кафедра" WHERE id=-960001;

  SET SESSION AUTHORIZATION schedule_bureau_client;
  PERFORM app_api.delete_faculty(administrator,faculty,replacement);
  IF EXISTS (SELECT FROM app_api.list_faculties(administrator) WHERE id=faculty) THEN
    RAISE EXCEPTION 'Faculty delete was not saved';
  END IF;
  RESET SESSION AUTHORIZATION;
END $$;

ROLLBACK TO SAVEPOINT faculty_crud_regression;
RELEASE SAVEPOINT faculty_crud_regression;
