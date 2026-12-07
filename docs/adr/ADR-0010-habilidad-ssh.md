# ADR-0010 — Cómo ejecuta comandos la habilidad SSH

- **Estado:** Propuesto
- **Fecha:** 2026-12-07
- **Decisores:** Alexander

## Contexto

El [ADR-0004](./ADR-0004-alcance-de-la-v1.md) mete en la v1 `aLX.IA.Ssh` con "comandos de un catálogo
cerrado, con SSH.NET", y el [ADR-0003](./ADR-0003-modelo-de-seguridad-y-permisos.md) descarta la
shell libre. Este ADR fija el formato del catálogo y cómo llegan los valores del modelo a la shell.

Fuerzas en juego:

- Muchos comandos útiles de diagnóstico necesitan un dato: qué servicio, cuántas líneas, qué ruta.
  Sin parámetros, el catálogo explota en variantes.
- Cualquier valor que llegue a una shell es una puerta a la inyección (`; rm -rf /`, `$(...)`).
- Conectar a un servidor sin comprobar su clave lo expone a un intermediario.

## Decisión

1. **Catálogo de comandos con nombre**, definido en la configuración. Cada comando tiene una línea
   de comando con marcadores `{nombre}`, una descripción y, por cada marcador, un parámetro con un
   **patrón** (expresión regular) que el valor entero debe cumplir. Cada destino dice qué comandos
   del catálogo admite.
2. **Doble control de los valores:** primero el patrón (con tiempo máximo de evaluación y sin
   caracteres de control), y después el valor va a la shell **entre comillas simples**, escapando
   las que lleve. Un valor es siempre un único argumento literal: `$(id)`, `;` o comillas no se
   interpretan.
3. **Dos herramientas:** `ssh_list_targets` (servidores con sus comandos, la línea de cada uno, sus
   parámetros y patrones) y `ssh_run` (servidor, comando y valores por nombre). Devuelve salida,
   salida de error y código de salida; un código distinto de cero es un resultado, no un fallo.
4. **Clave del servidor fija:** cada destino lleva la huella SHA-256 de la clave de su servidor
   (`ssh-keygen -lf`). Si no coincide, no se conecta (`host_key_mismatch`). No hay "confiar la
   primera vez".
5. **Credenciales:** clave privada (preferida) o usuario y contraseña. Con contraseña se ofrecen los
   métodos `password` y `keyboard-interactive` (este solo responde a las preguntas ocultas). La
   contraseña y la frase de paso son secretos que se piden por nombre en cada llamada
   ([ADR-0011](./ADR-0011-secretos-por-nombre.md)), nunca valores en el fichero de configuración. La
   huella del servidor es obligatoria en los dos casos. Los errores no muestran el host ni las
   credenciales.
6. **Límites:** 10 s para conectar, 30 s por comando (después se cancela) y 32 KB de cada salida.
   Si una salida se corta, se guarda el final, que en un log es lo reciente.
7. **El catálogo se valida al construir la habilidad:** marcadores y parámetros coinciden, los
   patrones compilan, cada destino tiene huella y credenciales, y sus comandos existen.
8. **Defensa en el recurso:** el usuario SSH debería poder leer solo lo que el catálogo necesita
   (sin `sudo`, grupo `systemd-journal` o `adm` para los logs). Quien configura el catálogo declara
   comandos de lectura: la habilidad no puede saber si un comando escribe.

## Alternativas consideradas

| Alternativa | Pros | Contras | Por qué no |
|-------------|------|---------|-----------|
| Shell libre con lista de comandos prohibidos | Máxima flexibilidad | Imposible de acotar; descartado en el ADR-0003 | Regla del ADR-0003 |
| Comandos sin parámetros | Sin inyección posible | Un comando por cada servicio y cada número de líneas | Patrones y comillas dan el mismo control con muchos menos comandos |
| Solo patrón, sin comillas | Más simple | Un patrón demasiado ancho deja pasar metacaracteres | Las dos capas se cubren entre sí |
| `ForceCommand` en el servidor | Control en el servidor | Un script de despacho propio que mantener en cada VPS | Compatible: se puede añadir encima sin cambiar la habilidad |
| Confiar en la clave la primera vez | Menos configuración | Expuesto a un intermediario en la primera conexión | Una huella en la configuración no cuesta nada |

## Consecuencias

- **Positivas:** el modelo diagnostica con comandos conocidos y auditados, sin poder escribir una
  línea de comando.
- **Negativas / coste:** un comando nuevo es un cambio de configuración. Cada conexión es nueva (no
  hay reutilización), lo que suma uno o dos segundos por llamada. La salida completa se recibe en
  memoria antes de recortarla; el tiempo máximo la acota.
- **Riesgos y mitigaciones:** un comando mal elegido en el catálogo (uno que escriba, o un patrón
  `.*` en un argumento que el comando interpreta como opción) es responsabilidad de quien lo
  configura: `ssh_list_targets` lo enseña todo, y la auditoría registra cada valor.
- **Puertas que abre/cierra:** comandos que escriben, con aprobación humana, encajan en el mismo
  formato con efecto `Write` o `Destructive` (ADR-0003).

## Referencias

- [ADR-0003](./ADR-0003-modelo-de-seguridad-y-permisos.md) ·
  [ADR-0004](./ADR-0004-alcance-de-la-v1.md)
- [SSH.NET](https://github.com/sshnet/SSH.NET)
