# ADR-0009 — Cómo lee API la habilidad HTTP

- **Estado:** Propuesto
- **Fecha:** 2026-12-07
- **Decisores:** Alexander

## Contexto

El [ADR-0004](./ADR-0004-alcance-de-la-v1.md) mete en la v1 un `GET` mínimo a hosts permitidos, y el
[ADR-0003](./ADR-0003-modelo-de-seguridad-y-permisos.md) fija sus reglas: solo `GET`, solo a hosts de
una lista, sin redirecciones fuera de ella, con tamaño máximo y con las credenciales puestas por la
habilidad. Este ADR concreta el contrato.

Fuerzas en juego:

- La amenaza principal de un `GET` en manos de un modelo es la exfiltración: llevarse en la URL
  datos que ha leído de otra herramienta. Contra eso, lo que cuenta es a dónde puede llegar.
- Las API de una GMAO suelen colgar de una ruta base (`/api/v1/`) y llevar un token.
- Un modelo pequeño necesita ver el cuerpo de un 404 o un 500 para entender qué ha pedido mal.

## Decisión

1. **Destinos por alias con una dirección base completa** (esquema, host, puerto y ruta). El modelo
   solo da una ruta relativa, con parámetros si quiere; nunca un host ni un esquema.
2. **Toda petición queda bajo la dirección base:** misma combinación de esquema, host y puerto, y una
   ruta que empieza por la de la base. Se rechazan `..` (también codificado), `\` y caracteres de
   control antes de enviar nada. Las barras iniciales se quedan dentro de la API.
3. **Redirecciones manuales:** como mucho 3, y solo si siguen bajo la base; si no, `redirect_outside`
   sin decir a dónde iban. Sin cookies.
4. **Solo dos herramientas:** `http_list_targets` y `http_get`. El resultado trae el código de
   estado (un error HTTP es una respuesta, no un fallo), el tipo de contenido, unas pocas cabeceras
   útiles (nunca `Set-Cookie`) y el cuerpo como texto si es texto (JSON, XML, CSV, YAML...).
5. **Límites:** se descarga como mucho 1 MB y se devuelven como mucho 32 KB de texto, con
   `truncated`. 30 s por petición, redirecciones incluidas. Un cuerpo binario no se devuelve: se
   dice su tipo y tamaño.
6. **Credenciales:** las cabeceras de cada destino (`Authorization`, por ejemplo) las pone la
   habilidad. Sus valores son secretos que se piden por nombre en cada llamada
   ([ADR-0011](./ADR-0011-secretos-por-nombre.md)). Ni el modelo, ni la auditoría, ni los errores ven el host ni el token.
7. **Sin dependencias:** `HttpClient` con `SocketsHttpHandler`. El constructor acepta un manejador
   propio para pruebas o para un anfitrión que use `IHttpClientFactory`.

## Alternativas consideradas

| Alternativa | Pros | Contras | Por qué no |
|-------------|------|---------|-----------|
| Lista de hosts y URL completa como argumento | Más flexible | El modelo elige el host: más fácil de manipular para exfiltrar | La dirección base la pone quien configura |
| Seguir redirecciones automáticamente | Más simple | Una redirección puede sacar la petición de la lista | Se siguen a mano y se comprueban |
| Devolver un error con 4xx y 5xx | Más "limpio" | El modelo pierde el cuerpo que explica el error | El estado y el cuerpo son la respuesta |
| Convertir HTML a texto | Leería páginas web | Es otra habilidad (web), fuera de la v1 | El HTML se devuelve tal cual, recortado |

## Consecuencias

- **Positivas:** el modelo puede consultar API de confianza sin poder llegar a otro sitio ni ver
  los tokens.
- **Negativas / coste:** una API nueva es un cambio de configuración. Las API que exigen `POST` para
  consultar (GraphQL, búsquedas complejas) quedan fuera.
- **Riesgos y mitigaciones:** la exfiltración dentro de una API permitida sigue siendo posible (un
  parámetro con datos): se acota eligiendo solo API de confianza y con la auditoría de argumentos
  completos. Un servidor que mienta en el tipo de contenido podría devolver binario como texto: el
  límite de tamaño lo acota.
- **Puertas que abre/cierra:** `POST` de consulta, imágenes como contenido para el modelo y la
  lectura de páginas web pueden venir después con su propio ADR.

## Referencias

- [ADR-0003](./ADR-0003-modelo-de-seguridad-y-permisos.md) ·
  [ADR-0004](./ADR-0004-alcance-de-la-v1.md)
