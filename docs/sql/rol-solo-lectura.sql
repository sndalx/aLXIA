-- Rol de solo lectura para aLXIA (ADR-0003, ADR-0008).
--
-- La habilidad de base de datos ya ejecuta cada llamada en una transacción de solo lectura que
-- deshace al terminar, pero la última defensa es el propio rol: aunque todo lo demás fallara, con
-- él no se puede escribir. Ejecútalo como propietario de la base de datos, cambiando los nombres
-- entre <>. La contraseña no se guarda en ningún fichero del repositorio.

CREATE ROLE alxia_lector LOGIN PASSWORD '<contraseña>'
    NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS
    CONNECTION LIMIT 5;

-- Aunque alguien desactivara la transacción de solo lectura, la sesión vuelve a empezar así.
ALTER ROLE alxia_lector SET default_transaction_read_only = on;
ALTER ROLE alxia_lector SET statement_timeout = '30s';
ALTER ROLE alxia_lector SET idle_in_transaction_session_timeout = '60s';

GRANT CONNECT ON DATABASE <base_de_datos> TO alxia_lector;

-- Por cada esquema que el modelo pueda leer:
GRANT USAGE ON SCHEMA <esquema> TO alxia_lector;
GRANT SELECT ON ALL TABLES IN SCHEMA <esquema> TO alxia_lector;
-- Las tablas que cree después el rol que ejecuta esto también serán legibles:
ALTER DEFAULT PRIVILEGES IN SCHEMA <esquema> GRANT SELECT ON TABLES TO alxia_lector;

-- Para que no pueda crear nada en public (por defecto desde PostgreSQL 15, explícito por si acaso):
REVOKE CREATE ON SCHEMA public FROM PUBLIC;

-- Comprobación: debe devolver 'on'.
-- SET ROLE alxia_lector; SHOW default_transaction_read_only; RESET ROLE;
