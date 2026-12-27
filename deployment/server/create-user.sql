\set ON_ERROR_STOP on
\set service_password `cat /run/secrets/db_password`
CREATE ROLE briefcase_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE PASSWORD :'service_password';
REVOKE ALL ON DATABASE briefcase FROM PUBLIC;
GRANT CONNECT, CREATE ON DATABASE briefcase TO briefcase_app;
REVOKE CREATE ON SCHEMA public FROM PUBLIC;
