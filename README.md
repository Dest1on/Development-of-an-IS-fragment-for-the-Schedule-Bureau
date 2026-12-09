# Development of an IS fragment for the Schedule Bureau

«Бюро расписаний ВУЗа» - настольное приложение для работы с расписанием, справочниками, документами и аналитикой. Меню и доступ к данным зависят от роли пользователя. Приложение использует C#, WinForms, .NET 10, PostgreSQL и LiveCharts2.

## Сборка и запуск

Нужны Windows 10 версии 2004 или новее, SDK .NET 10 и настроенная локальная база PostgreSQL 18 `schedule_bureau_course_dev`. Выполните в PowerShell из корня репозитория.

```powershell
& './scripts/build-schedule-bureau.ps1' -Configuration Release
& './scripts/start-schedule-bureau.ps1'
```

В PowerShell введите пароль технического пользователя `schedule_bureau_client`. В окне входа введите логин и пароль прикладного профиля. При первом входе с новым профилем смените пароль через меню «Разное».

## Подготовка базы данных

Для первоначальной установки нужна исходная база `schedule_bureau_lr4` с предметной схемой. Если `schedule_bureau_course_dev` уже настроена, можно сразу запускать приложение. Если есть только исходная база, создайте рабочую копию и примените миграции.

```powershell
& './sql/copy-course-database.ps1'
& './sql/apply-schedule-migrations.ps1'
& './sql/apply-auth-migrations.ps1' -EnableClient
```

Для уже существующей рабочей копии перед применением миграций создайте локальную папку `backups`. Для обновления базы с активным техническим логином запускайте `apply-auth-migrations.ps1` без `-EnableClient`.

```powershell
New-Item -ItemType Directory -Path './backups' -Force | Out-Null
```

Миграции 015–017 добавляют журнал администратора и детализацию аналитики, исправляют длительность старых занятий и добавляют свободные праздничные даты в настроенных учебных периодах.

Создайте прикладной профиль. Скрипт запрашивает пароль при запуске. Для ролей `inspector` и `methodist` укажите `-Faculty` с идентификатором факультета, для `teacher` укажите `-Teacher` с идентификатором преподавателя.

```powershell
& './scripts/verify-application-auth.ps1' -Provision -Login 'course-admin' -DisplayName 'Администратор курса' -Role administrator
```

## Локальная проверка

Проверка собирает Release и запускает формы с синтетическими данными. Она проверяет загрузку функциональных DLL, расписание, справочники, документы, аналитику, настройки и руководство без подключения к PostgreSQL.

```powershell
& './scripts/verify-application-auth.ps1' -LocalCheck
```
