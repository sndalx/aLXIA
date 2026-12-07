# ADR-0008 — Cómo consulta PostgreSQL la habilidad de base de datos

- **Estado:** Propuesto
- **Fecha:** 2026-12-07
- **Decisores:** Alexander

## Contexto

El [ADR-0004](./ADR-0004-alcance-de-la-v1.md) mete en la v1 `aLX.IA.Database` sobre PostgreSQL con
Npgsql, y el [ADR-0003](./ADR-0003-modelo-de-seguridad-y-permisos.md) exige que el solo lectura se
imponga en el recurso, no en el texto del SQL. Este ADR fija cómo.

Fuerzas en juego:

- El modelo escribe SQL libre. Analizar ese SQL para decidir si escribe es una carrera perdida:
  funciones con efectos, `COMMIT` en mitad de una cadena, `SET`, `COPY`...
- Npgsql, por defecto, parte un texto con `;` en varias sentencias: `SELECT 1; COMMIT; DELETE ...`
  saldría de cualquier transacción que hubiéramos abierto.
- Un modelo local con 32k de contexto se ahoga con resultados grandes, y una consulta mal hecha
  puede tardar minutos.
- La cadena de conexión es un secreto, y los errores de conexión de Npgsql llevan el host.

## Decisión

1. **Cuatro herramientas de lectura:** `db_list_targets`, `db_list_tables` (tablas y vistas con
   filas estimadas, si el rol puede leerlas y su comentario), `db_describe_table` (columnas,
   restricciones con su definición e índices) y `db_query`.
2. **Cada llamada va en una transacción `READ ONLY` con `statement_timeout` local** (30 s por
   defecto) que siempre se deshace al terminar. Nada de lo que haga una llamada se conserva.
3. **`db_query` ejecuta la consulta detrás de un cursor** (`DECLARE … CURSOR FOR <sql>`) enviado
   como comando de lote, que Npgsql manda sin partir:
   - El servidor rechaza más de una sentencia en un comando así, de modo que el modelo no puede
     encadenar un `COMMIT` ni nada detrás (`multiple_statements`).
   - Un cursor solo admite sentencias que devuelven filas (`SELECT`, `WITH`, `VALUES`, `TABLE`):
     `INSERT`, `SET`, `CALL` o `DO` dan `not_a_query` antes de ejecutarse.
   - Se piden solo las filas que se van a devolver (`FETCH`), con un tope de 500 por llamada, de
     32 KB de texto y de 2.000 caracteres por celda.
4. **Los valores llegan como texto**, tal como los escribe PostgreSQL, sea cual sea su tipo. Un
   tipo que Npgsql no conozca no rompe la consulta.
5. **La última defensa es el rol:** un usuario que solo tiene `SELECT` y `default_transaction_read_only
   = on`. El script está en [`docs/sql/rol-solo-lectura.sql`](../sql/rol-solo-lectura.sql).
6. **Secretos:** la contraseña se pide por nombre al almacén de secretos al abrir cada conexión
   ([ADR-0011](./ADR-0011-secretos-por-nombre.md)), y la cadena de conexión va sin ella. Ni el modelo, ni la auditoría, ni los errores
   la ven: un fallo de conexión es `connection_failed` con el alias, sin host.
7. **Errores útiles para corregir la consulta:** código SQLSTATE, mensaje, pista y posición del
   error contada sobre el SQL del modelo, no sobre el del cursor.
8. **Pruebas:** las que no necesitan servidor corren siempre; las de integración corren contra el
   VPS cuando la variable `ALXIA_TEST_PG` tiene una cadena de conexión, y si no se omiten con aviso.
   Leen solo el catálogo, así que no necesitan tablas propias.

## Alternativas consideradas

| Alternativa | Pros | Contras | Por qué no |
|-------------|------|---------|-----------|
| Analizar el SQL y permitir solo `SELECT` | Error temprano y claro | Las funciones con efectos y los trucos de sintaxis lo burlan | El control está en la transacción, el cursor y el rol; el texto no decide nada |
| Envolver la consulta en `SELECT * FROM (<sql>) LIMIT n` | Funciona con cualquier `SELECT` | Un comentario `--` al final rompe el envoltorio; el orden no está garantizado | El cursor no modifica la consulta |
| Desactivar la partición de Npgsql con su interruptor global | Mismo efecto que el lote | Afecta a todo el proceso anfitrión | El comando de lote lo hace solo para esta consulta |
| Devolver los valores con su tipo JSON (números, booleanos) | Más compacto | Cada tipo de PostgreSQL necesita su conversión; los raros fallan | El texto sirve para todos y el modelo lo lee igual |
| Herramienta `db_explain` | Ayuda a optimizar | `EXPLAIN ANALYZE` ejecuta la consulta | Fuera de la v1 |

## Consecuencias

- **Positivas:** el modelo puede explorar el esquema y consultar con varias capas que se cubren
  entre sí; ninguna depende de que el SQL "parezca" de lectura.
- **Negativas / coste:** `SHOW`, `EXPLAIN` y los procedimientos que devuelven filas no se pueden
  ejecutar. Una consulta que solo cabe ordenada en el servidor lee entero lo que necesite antes de
  devolver las primeras filas, limitado por el tiempo máximo.
- **Riesgos y mitigaciones:** sin VPS no se ha probado contra un servidor real; las pruebas de
  integración están listas para cuando estén los datos de conexión. Un rol con más permisos de los
  debidos seguiría sin poder escribir por la transacción, pero podría leer más de lo previsto: los
  esquemas que ve el modelo los decide el rol.
- **Puertas que abre/cierra:** otros motores (SQL Server, MySQL) irían en habilidades aparte con el
  mismo contrato de herramientas.

## Referencias

- [ADR-0003](./ADR-0003-modelo-de-seguridad-y-permisos.md) ·
  [ADR-0004](./ADR-0004-alcance-de-la-v1.md)
- [Npgsql: lotes y comandos](https://www.npgsql.org/doc/basic-usage.html) ·
  [PostgreSQL: DECLARE](https://www.postgresql.org/docs/current/sql-declare.html)
