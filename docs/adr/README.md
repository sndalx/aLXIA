# Registro de Decisiones Arquitectónicas (ADR)

> Un **ADR** (Architecture Decision Record) captura una decisión estructural: su **contexto**, la
> **decisión** tomada, las **alternativas** consideradas y sus **consecuencias**. Es el "porqué"
> del proyecto, y es **inmutable**: una decisión no se edita, se **supera** con un ADR nuevo.

## Reglas

1. **Numeración correlativa** e inmutable: `ADR-000N-titulo-kebab.md`.
2. **Un ADR por decisión.** No mezclar.
3. **No se borran ni reescriben.** Si una decisión cambia, se crea un ADR nuevo que marca al
   anterior como *Superado por ADR-000M*, y el anterior se marca *Superado*.
4. **Estados:** `Propuesto` → `Aceptado` → (`Superado` | `Obsoleto`). Mientras un ADR está en
   `Propuesto` sí se puede corregir; deja de editarse al pasar a `Aceptado`.
5. Toda dependencia estructural nueva (un paquete de terceros en el núcleo, una habilidad nueva,
   un cambio en el modelo de permisos) **requiere** un ADR.

Plantilla: [PLANTILLA_ADR.md](./PLANTILLA_ADR.md).

## Índice

| ADR | Decisión | Estado |
|-----|----------|--------|
| [0001](./ADR-0001-nombre-y-namespaces.md) | Nombre de producto aLXIA, raíz `aLX.IA`, código en inglés y vocabulario habilidad/herramienta | Aceptado |
| [0002](./ADR-0002-frontera-entre-nucleo-e-ia.md) | El núcleo depende de las abstracciones de Microsoft.Extensions.AI, y de ningún proveedor ni protocolo | Aceptado |
| [0003](./ADR-0003-modelo-de-seguridad-y-permisos.md) | Denegar por defecto, solo lectura impuesta en el recurso, destinos con alias y auditoría | Aceptado |
| [0004](./ADR-0004-alcance-de-la-v1.md) | Alcance de la v1 y lo que no se reimplementa | Aceptado |
| [0005](./ADR-0005-pdf-hojas-de-calculo-e-imagenes.md) | La habilidad de ficheros lee PDF, hojas de cálculo e imágenes | Aceptado |
| [0006](./ADR-0006-word-y-busqueda-en-documentos.md) | La habilidad de ficheros lee Word y busca dentro de PDF, Excel y Word | Aceptado |
| [0007](./ADR-0007-paginas-de-pdf-como-imagen.md) | Las páginas escaneadas de un PDF se leen con el modelo de visión | Aceptado |
| [0008](./ADR-0008-habilidad-de-base-de-datos.md) | Cómo consulta PostgreSQL la habilidad de base de datos | Propuesto |
| [0009](./ADR-0009-habilidad-http.md) | Cómo lee API la habilidad HTTP | Propuesto |
| [0010](./ADR-0010-habilidad-ssh.md) | Cómo ejecuta comandos la habilidad SSH | Propuesto |
| [0011](./ADR-0011-secretos-por-nombre.md) | Las habilidades piden los secretos por nombre | Propuesto |
