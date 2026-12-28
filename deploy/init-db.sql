-- Only local socket connections can administer the cluster.
ALTER ROLE postgres PASSWORD NULL;
\getenv app_user APP_USER
\getenv app_password APP_PASSWORD
\getenv app_database POSTGRES_DB
CREATE ROLE :"app_user" LOGIN PASSWORD :'app_password';
ALTER DATABASE :"app_database" OWNER TO :"app_user";
