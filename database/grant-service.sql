-- Gives the role of one service access to its own database only.
-- Run it after every migration, because new tables start without privileges.
-- Variables: database, role, privileges (for example: SELECT, INSERT)

REVOKE ALL ON DATABASE :"database" FROM PUBLIC;
GRANT CONNECT ON DATABASE :"database" TO :"role";

GRANT USAGE ON SCHEMA public TO :"role";
REVOKE ALL ON ALL TABLES IN SCHEMA public FROM :"role";
GRANT :privileges ON ALL TABLES IN SCHEMA public TO :"role";
REVOKE ALL ON "__EFMigrationsHistory" FROM :"role";
