# ADR-0001 — Nombre de producto aLXIA, raíz `aLX.IA` y vocabulario del proyecto

- **Estado:** Aceptado
- **Fecha:** 2026-12-07
- **Decisores:** Alexander

## Contexto

Arrancamos un conjunto de bibliotecas .NET 10 que ofrecen habilidades (SSH, base de datos, HTTP,
ficheros) para que un LLM las use como herramientas, con Ollama en local o con Claude por API. El
repositorio se llama `aLXIA`. Antes de escribir código hay que fijar cómo se llaman los
ensamblados, los namespaces y los conceptos, porque cambiarlos después rompe a quien los consuma.

Fuerzas en juego:

- `aLXIA` escrito tal cual como raíz de namespace no sigue la convención de .NET ni encaja con
  el resto de repositorios (`aLX.GanttBlazorControl`).
- El proyecto convive con los nombres de Microsoft.Extensions.AI y de MCP (`AIFunction`, *tool*),
  que están en inglés. En OOTT_Manager_NG el dominio va en español (su ADR-0006), pero aquello es
  un dominio de negocio y esto es una biblioteca técnica.
- En la GMAO, "capacidad" ya significa permiso de usuario (ADR-0033 y ADR-0034 de OOTT). Y "skill"
  se asocia hoy también a las carpetas de instrucciones de Anthropic.
- Los nombres y descripciones de herramienta los lee el modelo, así que su idioma afecta al
  acierto, sobre todo en modelos locales.

## Decisión

1. **Nombre de producto y de repositorio:** `aLXIA`.
2. **Raíz de namespaces y de ensamblados:** `aLX.IA`. Cada proyecto se llama igual que su
   namespace raíz y que su futuro paquete.
3. **Reparto de proyectos** (el detalle de dependencias lo fija el ADR-0002):
   - `aLX.IA`: contratos, política, auditoría y catálogo de herramientas.
   - `aLX.IA.Database`, `aLX.IA.Ssh`, `aLX.IA.Files`, `aLX.IA.Http`: una
     habilidad por proyecto.
   - `aLX.IA.Mcp`: adaptador que publica el catálogo como servidor MCP.
   - `aLX.IA.Console` (en `samples/`): anfitrión de prueba.
   - Pruebas: `<Proyecto>.Tests`.
4. **Idioma:** identificadores de código en inglés. Documentación, ADR y mensajes de commit en
   español.
5. **Vocabulario:**
   - **Habilidad** (*skill*): un paquete cohesivo, con su configuración y su política (SSH, BD).
   - **Herramienta** (*tool*): cada función que el modelo puede llamar (`db_query`, `ssh_run`).
   - **Destino** (*target*): un recurso concreto con alias sobre el que actúa una herramienta
     (un servidor, una base de datos, una carpeta raíz).
   - **Anfitrión** (*host*): el proceso que une un modelo con el catálogo (la consola, el
     servidor MCP, en el futuro la GMAO).
   - No se usa "capacidad".
6. **Nombres de herramienta** en `snake_case` con el prefijo de su habilidad (`db_`, `ssh_`,
   `file_`, `http_`), estables e iguales en todos los idiomas.
7. **Descripciones de herramienta y de parámetros** configurables por idioma, con **español por
   defecto**. El juego de tareas de la v1 (ADR-0004) mide si el inglés mejora el acierto.
8. Lo específico de la GMAO no entra en este repositorio. Cuando llegue, vivirá en el suyo con su
   propia raíz (previsiblemente `OOTT.IA.*`).

## Alternativas consideradas

| Alternativa | Pros | Contras | Por qué no |
|-------------|------|---------|-----------|
| Raíz `aLXIA.*` literal | Coincide con el repositorio | Rompe la convención de .NET y la de los otros repositorios | La marca queda en el nombre de producto, no hace falta en el namespace |
| Producto `aLXIACore` con raíz `aLX.IACore` (primera propuesta) | Era el nombre de la carpeta de trabajo inicial | "Core" en la raíz sobra y alarga todos los nombres | El repositorio se creó como `aLXIA` y Alexander prefiere `aLX.IA` |
| Raíz `aLX.Skills` o `aLX.Habilidades` | Describe lo que es; no dice "IA" donde el valor es la política y las habilidades | Se aleja del nombre del repositorio; "Skills" es ambiguo en 2026 | Alexander prefiere `aLX.IA` |
| Identificadores en español, como en OOTT | Coherencia con la GMAO | Mezcla constante con `AIFunction`, `Tool`, `Target` de las bibliotecas base | Es una biblioteca técnica, no un dominio de negocio |
| Descripciones de herramienta solo en inglés | Lo habitual en los ejemplos y en el entrenamiento de los modelos | Los usuarios y los datos son en español | Se deja configurable y se mide en vez de suponerlo |

## Consecuencias

- **Positivas:** nombres coherentes con el resto de repositorios y con .NET; un vocabulario corto
  que no choca con el de la GMAO.
- **Negativas / coste:** el nombre de producto (`aLXIA`) y la raíz (`aLX.IA`) no son
  idénticos. El proyecto raíz `aLX.IA` hace de núcleo sin llamarse `.Core`.
- **Riesgos y mitigaciones:** mantener descripciones en dos idiomas puede dejarlas desfasadas. Se
  mitiga con español como única fuente obligatoria y el inglés solo si la medición lo justifica.
- **Puertas que abre/cierra:** renombrar la raíz tras publicar paquetes exigiría un ADR nuevo y
  una versión mayor.

## Referencias

- [ADR-0002](./ADR-0002-frontera-entre-nucleo-e-ia.md) ·
  [ADR-0004](./ADR-0004-alcance-de-la-v1.md)
- Documento de exploración y benchmark: <https://claude.ai/artifact/H6GAjC54CiezqZ2R6RLKZ6>
- OOTT_Manager_NG, ADR-0006 (idioma del dominio) y ADR-0033 (el valor de la capacidad).
